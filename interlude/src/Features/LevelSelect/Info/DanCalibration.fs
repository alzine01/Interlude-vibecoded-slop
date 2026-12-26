namespace Interlude.Features.LevelSelect

open System
open System.Globalization
open System.IO
open System.Text
open System.Text.RegularExpressions
open System.Threading
open Percyqaz.Common
open Percyqaz.Flux.UI
open Percyqaz.Flux.Windowing
open Prelude
open Prelude.Charts
open Prelude.Data.ChartDatabase
open Prelude.Calculator.Dan
open Interlude.Content
open Interlude.UI

/// One labelled 4K rice chart: what the calculator measured, what it decided, and the dan the
/// difficulty name claims
type private CalibrationSample =
    {
        Dan: float
        Sr: float
        Choke: float
        Msd: float
        DpSr: float
        DpChoke: float
        DpMsd: float
        Dp: float
        Pack: string
    }

/// Rates every chart in the library at 1.00x and writes what the dan calculator measured, next to the
/// dan its difficulty name claims, so the ruler tables can be checked against real labels instead of
/// guesses. One row per chart in Data/dan_calibration.tsv, plus a short per-dan summary in
/// Data/dan_calibration_summary.txt that fits the rulers, reports how far off the blend is, and works
/// out what mix of the three opinions the library would have preferred.
module DanCalibration =

    let private greek =
        [
            "alpha", 11.0
            "beta", 12.0
            "gamma", 13.0
            "delta", 14.0
            "epsilon", 15.0
            "zeta", 16.0
            "eta", 17.0
            "theta", 18.0
            "iota", 19.0
            "kappa", 20.0
        ]

    let private ordinal_pattern = Regex(@"^(\d{1,2})(?:st|nd|rd|th)$", RegexOptions.IgnoreCase)

    /// The dan marker of one tilde-delimited piece of a difficulty name: "Delta", "Zeta Speed",
    /// "3rd", "Epsilon++". Only the first word counts, and it has to be a dan word on its own, so a
    /// song called "Palette GAMMA" cannot claim to be a 13 while the chart is a 5th.
    let private dan_of_token (token: string) : float option =
        let word =
            token
                .Trim()
                .Trim('+', '-')
                .Split([| ' '; '\t' |], StringSplitOptions.RemoveEmptyEntries)
            |> Array.tryHead

        match word with
        | None -> None
        | Some w ->
            let w = w.Trim().ToLowerInvariant()

            match greek |> List.tryPick (fun (candidate, dan) -> if candidate = w then Some dan else None) with
            | Some dan -> Some dan
            | None ->
                let m = ordinal_pattern.Match w

                if m.Success then
                    Some(float (Int32.Parse(m.Groups.[1].Value, CultureInfo.InvariantCulture)))
                else
                    None

    /// The dan a difficulty name claims, e.g. "Volcanic ~ Delta ~ (Marathon)" or "~ Epsilon ~".
    /// REFORM names put the marker in its own tilde segment, so the segments are read from the end -
    /// the marker is nearly always the one just before the trailing "(Marathon)". Names without
    /// tildes fall back to scanning the whole name.
    let official_dan (difficulty_name: string) : float option =
        let segments =
            difficulty_name.Split('~')
            |> Array.map (fun s -> s.Trim())
            |> Array.filter (fun s -> s <> "")

        let from_segments =
            if segments.Length = 0 then
                None
            else
                segments |> Array.rev |> Array.tryPick dan_of_token

        match from_segments with
        | Some dan -> Some dan
        | None ->
            // no tilde segments (or none of them carried a marker): scan every word of the name
            difficulty_name.Split([| ' '; '\t' |], StringSplitOptions.RemoveEmptyEntries)
            |> Array.tryPick dan_of_token

    /// "Dan ~ REFORM ~ StaminaMap Pack" -> "StaminaMap Pack"
    let private pack_of (title: string) : string =
        let parts = title.Split('~')

        if parts.Length >= 3 then
            parts.[parts.Length - 1].Trim()
        else
            title

    let private running = ref false
    let private gate = obj ()

    let is_running () : bool = running.Value

    let private file_path () : string = Path.Combine(get_game_folder "Data", "dan_calibration.tsv")
    let private summary_path () : string = Path.Combine(get_game_folder "Data", "dan_calibration_summary.txt")

    let private clean (text: string) : string =
        text.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ')

    let private num (x: float) : string = x.ToString("0.####", CultureInfo.InvariantCulture)

    let private median (values: float array) : float =
        if values.Length = 0 then
            nan
        else
            let sorted = Array.sort values
            let mid = sorted.Length / 2

            if sorted.Length % 2 = 0 then
                0.5 * (sorted.[mid - 1] + sorted.[mid])
            else
                sorted.[mid]

    let private mean_of (values: float array) : float =
        if values.Length = 0 then nan else Array.average values

    let private rms_of (values: float array) : float =
        if values.Length = 0 then nan
        else sqrt (values |> Array.averageBy (fun v -> v * v))

    let private correlation (xs: float array) (ys: float array) : float =
        if xs.Length < 3 || xs.Length <> ys.Length then
            nan
        else
            let mx = Array.average xs
            let my = Array.average ys
            let sxy = Array.map2 (fun x y -> (x - mx) * (y - my)) xs ys |> Array.sum
            let sxx = xs |> Array.sumBy (fun x -> (x - mx) ** 2.0)
            let syy = ys |> Array.sumBy (fun y -> (y - my) ** 2.0)

            if sxx <= 0.0 || syy <= 0.0 then nan else sxy / sqrt (sxx * syy)

    /// Least squares y = a + b*x, returned with the residual so a bad fit is obvious
    let private fit (points: (float * float) array) : float * float * float =
        if points.Length < 5 then
            nan, nan, nan
        else
            let xbar = points |> Array.averageBy fst
            let ybar = points |> Array.averageBy snd
            let sxx = points |> Array.sumBy (fun (x, _) -> (x - xbar) ** 2.0)
            let sxy = points |> Array.sumBy (fun (x, y) -> (x - xbar) * (y - ybar))

            if sxx <= 0.0 then
                nan, nan, nan
            else
                let b = sxy / sxx
                let a = ybar - b * xbar
                let rms = sqrt (points |> Array.averageBy (fun (x, y) -> (y - (a + b * x)) ** 2.0))
                a, b, rms

    /// The best convex mix of the three opinions against the band centres, in 0.05 steps.
    /// If this lands near the weights the blend already uses, the blend is not the thing to change.
    let private best_mix (rows: CalibrationSample array) : float * float * float * float =
        let mutable best_err = infinity
        let mutable b_sr = 0.0
        let mutable b_choke = 0.0
        let mutable b_msd = 0.0

        for i in 0 .. 20 do
            for j in 0 .. 20 - i do
                let w_sr = float i / 20.0
                let w_choke = float j / 20.0
                let w_msd = 1.0 - w_sr - w_choke

                let err =
                    rows
                    |> Array.map (fun s -> w_sr * s.DpSr + w_choke * s.DpChoke + w_msd * s.DpMsd - (s.Dan + 0.5))
                    |> rms_of

                if err < best_err then
                    best_err <- err
                    b_sr <- w_sr
                    b_choke <- w_choke
                    b_msd <- w_msd

        best_err, b_sr, b_choke, b_msd

    let private od_of (meta: ChartMeta) : float =
        meta.Origins
        |> Seq.tryPick (function
            | ChartOrigin.Osu o -> Some(float o.SourceOD)
            | _ -> None)
        |> Option.defaultValue Adapter.DEFAULT_OD

    let private write_summary
        (path: string)
        (seen: int, written: int, labelled: int)
        (rows: CalibrationSample array)
        : string array =
        let lines = ResizeArray<string>()

        let add (line: string) = lines.Add line

        let dev_of (sample: CalibrationSample) : float = sample.Dp - (sample.Dan + 0.5)

        add "Interlude dan calibration summary"
        add ""
        add (sprintf "%i charts scanned, %i rated, %i with an official dan in the difficulty name" seen written labelled)
        add (sprintf "%i of those are 4K rice (no holds, MSD available) - everything below uses only those" rows.Length)
        add ""
        add "An official dan is the floor of a one dan wide band: Epsilon covers 15.00 to 15.99."
        add "Each ruler is anchored at the middle of its band, so an average chart labelled Epsilon"
        add "should read 15.50, not 15.00. dev is our dp minus that centre (dan + 0.5) and is the"
        add "number that says whether we run high or low. A band with only a few charts is noisy."
        add ""
        add "dan    n  | med msd | med sr | med choke | med dp |   dev | band rms"

        for dan, group in rows |> Array.groupBy (fun (s: CalibrationSample) -> s.Dan) |> Array.sortBy fst do
            let column (pick: CalibrationSample -> float) = group |> Array.map pick |> median
            let dp_med = column (fun s -> s.Dp)

            add (
                sprintf
                    "%4.2f %4i | %7.2f | %6.2f | %9.1f | %6.2f | %+5.2f | %8.2f"
                    dan
                    group.Length
                    (column (fun s -> s.Msd))
                    (column (fun s -> s.Sr))
                    (column (fun s -> s.Choke))
                    dp_med
                    (dp_med - dan - 0.5)
                    (group |> Array.map dev_of |> rms_of)
            )

        add ""

        let report (name: string, pick: CalibrationSample -> float) =
            let points = rows |> Array.map (fun s -> (pick s, s.Dan))
            let a, b, rms = fit points
            add (sprintf "dan = %7.3f + %7.4f * %-5s  (rms %.2f dan, %i points)" a b name rms rows.Length)

            if not (Double.IsNaN b) && b <> 0.0 then
                let ladder (dan: float) = (dan - a) / b

                add (
                    sprintf
                        "  -> that ladder says: dan 12 = %s, 14 = %s, 15 = %s, 16 = %s, 18 = %s"
                        (num (ladder 12.0))
                        (num (ladder 14.0))
                        (num (ladder 15.0))
                        (num (ladder 16.0))
                        (num (ladder 18.0))
                )

        add "fits of official dan against each measurement (lower rms = better single number predictor):"
        report ("msd", fun s -> s.Msd)
        report ("sr", fun s -> s.Sr)
        report ("choke", fun s -> s.Choke)
        add ""

        if rows.Length > 0 then
            let dev = rows |> Array.map dev_of
            add (sprintf "our dp minus band centre: mean %+.2f, rms %.2f dan over %i charts" (mean_of dev) (rms_of dev) rows.Length)

            let high = rows |> Array.filter (fun s -> s.Dan >= 11.0)

            if high.Length > 0 then
                let dev_high = high |> Array.map dev_of

                add (
                    sprintf
                        "  restricted to dan 11 and up: mean %+.2f, rms %.2f dan over %i charts - this is the band that gets played"
                        (mean_of dev_high)
                        (rms_of dev_high)
                        high.Length
                )

            if rows.Length >= 8 then
                let mix_err, w_sr, w_choke, w_msd = best_mix rows

                add (
                    sprintf
                        "best mix of the three opinions here: sr %.2f choke %.2f msd %.2f -> rms %.2f dan"
                        w_sr
                        w_choke
                        w_msd
                        mix_err
                )

                if high.Length >= 8 then
                    let mix_err_high, h_sr, h_choke, h_msd = best_mix high

                    add (
                        sprintf
                            "  the same for dan 11 and up: sr %.2f choke %.2f msd %.2f -> rms %.2f dan"
                            h_sr
                            h_choke
                            h_msd
                            mix_err_high
                    )

                // How much of the error is simply the chart sitting off its own band's typical MSD,
                // i.e. the label being loose rather than us being wrong
                let msd_off_band =
                    rows
                    |> Array.groupBy (fun s -> s.Dan)
                    |> Array.collect (fun (_, group) ->
                        let band_median = group |> Array.map (fun s -> s.Msd) |> median
                        group |> Array.map (fun s -> s.Msd - band_median)
                    )

                let r = correlation msd_off_band dev

                if not (Double.IsNaN r) then
                    add (
                        sprintf
                            "%.0f%% of the squared error is the chart sitting off its own band's typical msd (corr %.2f) - that part is label scatter, not us"
                            (100.0 * r * r)
                            r
                    )

            let packs = rows |> Array.groupBy (fun s -> s.Pack) |> Array.sortBy fst

            if packs.Length > 1 then
                add "per pack, same labels from different packs - a gap here is the packs disagreeing, not us:"

                for pack, group in packs do
                    let d = group |> Array.map dev_of

                    add (sprintf "  %-24s n=%3i mean %+5.2f rms %4.2f" pack group.Length (mean_of d) (rms_of d))

            add (sprintf "the same against the band floor: mean %+.2f dan - that gap is the band convention, not an error" (mean_of (rows |> Array.map (fun s -> s.Dp - s.Dan))))

        let result = lines.ToArray()
        File.WriteAllLines(path, result)
        result

    let private scan () : unit =
        let rate = 1.0f<rate>
        let metas = Content.Charts.Entries |> Seq.toArray
        let path = file_path ()
        let summary = summary_path ()
        let mutable seen = 0
        let mutable written = 0
        let mutable labelled = 0
        let mutable skipped = 0
        let samples = ResizeArray<CalibrationSample>()

        Logging.Info "Dan calibration: %i charts in library" metas.Length

        let writer = new StreamWriter(path, false, UTF8Encoding false)
        writer.AutoFlush <- true

        // The model's own feature vector beside the calibration export: with this, a candidate
        // correction can be scored on exactly these charts before it ships, instead of being
        // released and judged by the next calibration run.
        let feat_path = Path.Combine(get_game_folder "Data", "dan_calibration_features.tsv")
        let feat_writer = new StreamWriter(feat_path, false, UTF8Encoding false)
        feat_writer.AutoFlush <- true

        try
            writer.WriteLine(
                "hash\ttitle\tdifficulty\tkeys\tbpm\tnotes\tlength_s\tofficial_dan\tlabel\tdp\tis_ln\t"
                + "sr\tchoke\tmsd\tdp_sr\tdp_choke\tdp_msd\tw_sr\tw_choke\tw_msd\tfamily\tsk_key\t"
                + "jd\tjump\tln_ratio\thas_msd\tboost\tpre_dp"
            )

            feat_writer.WriteLine(
                "hash\t" + String.Join("\t", [| for i in 0 .. 97 -> "f" + string i |])
            )

            let feature_count = 98

            for meta in metas do
                seen <- seen + 1

                try
                    match Content.Charts.GetChart(meta.Hash) with
                    | Ok chart ->
                        let note_data = chart.ToNoteData()
                        let official = official_dan meta.DifficultyName

                        let result =
                            DanCalc.analyze_cached(
                                meta.Hash,
                                "calibration",
                                rate,
                                note_data,
                                meta.BPM,
                                od_of meta
                            )

                        match result with
                        | Some result ->
                            match result.Debug with
                            | Some d ->
                                let fields: string array =
                                    [|
                                        meta.Hash
                                        clean meta.Title
                                        clean meta.DifficultyName
                                        string meta.Keys
                                        string meta.BPM
                                        string note_data.Notes.Length
                                        num (float (chart.LastNote - chart.FirstNote) / 1000.0)
                                        (match official with
                                         | Some dan -> num dan
                                         | None -> "")
                                        Format.format result
                                        num d.FinalDp
                                        (if result.IsLn then "1" else "0")
                                        num d.RawSr
                                        num d.ChokeNps
                                        num d.MsdOverall
                                        num d.DpSr
                                        num d.DpChoke
                                        num d.DpMsd
                                        num d.WSr
                                        num d.WChoke
                                        num d.WMsd
                                        d.Family
                                        d.SkKey
                                        num d.JackDensity
                                        num d.JumpRatio
                                        num d.LnRatio
                                        (if d.HasMsd then "1" else "0")
                                        // the fitted layer's contribution and the dan without it, so
                                        // an export can be used as training rows without guessing
                                        num d.BoostCorr
                                        num (d.FinalDp - d.BoostCorr)
                                    |]

                                if d.RidgeFeatures.Length = feature_count then
                                    let values: string array =
                                        [| yield meta.Hash
                                           for v in d.RidgeFeatures -> num v |]

                                    feat_writer.WriteLine(String.Join("\t", values))

                                writer.WriteLine(String.Join("\t", fields))
                                written <- written + 1

                                match official with
                                | Some dan ->
                                    labelled <- labelled + 1

                                    if meta.Keys = 4 && not result.IsLn && d.HasMsd then
                                        samples.Add(
                                            {
                                                Dan = dan
                                                Sr = d.RawSr
                                                Choke = d.ChokeNps
                                                Msd = d.MsdOverall
                                                DpSr = d.DpSr
                                                DpChoke = d.DpChoke
                                                DpMsd = d.DpMsd
                                                Dp = d.FinalDp
                                                Pack = pack_of meta.Title
                                            }
                                        )
                                | None -> ()
                            | None -> skipped <- skipped + 1
                        | None -> skipped <- skipped + 1
                    | Error _ -> skipped <- skipped + 1
                with err ->
                    skipped <- skipped + 1
                    Logging.Debug "Dan calibration: skipped %s (%O)" meta.Hash err

                if seen % 100 = 0 then
                    Logging.Info "Dan calibration: %i/%i charts" seen metas.Length
        finally
            writer.Dispose()
            feat_writer.Dispose()

        Logging.Info
            "Dan calibration: wrote %i rows (%i with an official dan, %i skipped) to %s"
            written
            labelled
            skipped
            path

        let summary_lines = write_summary summary (seen, written, labelled) (samples.ToArray())

        for line in summary_lines do
            Logging.Info "Dan calibration: %s" line

        GameThread.defer (fun () ->
            Notifications.action_feedback(Icons.BAR_CHART, %"dancalc.calibration.finished", summary_path ()))

    let start () : unit =
        lock
            gate
            (fun () ->
                if not running.Value then
                    running.Value <- true

                    let thread =
                        new Thread(
                            ThreadStart(fun () ->
                                try
                                    scan ()
                                with err ->
                                    Logging.Error "Dan calibration failed: %O" err

                                running.Value <- false
                            )
                        )

                    thread.IsBackground <- true
                    thread.Name <- "Dan calibration"
                    thread.Start()

                    Logging.Info "Dan calibration: started, writing %s" (file_path ())

                    GameThread.defer (fun () ->
                        Notifications.action_feedback(
                            Icons.BAR_CHART,
                            %"dancalc.calibration.started",
                            %"dancalc.calibration.started.body"
                        ))
                else
                    Logging.Info "Dan calibration: already running"
            )
