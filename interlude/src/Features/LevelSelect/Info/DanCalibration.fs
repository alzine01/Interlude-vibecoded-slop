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

/// Rates every chart in the library at 1.00x and writes what the dan calculator measured, next to the
/// dan its difficulty name claims, so the ruler tables can be fitted against real labels instead of
/// guesses. One row per chart in Data/dan_calibration.tsv, plus a short per-dan summary in
/// Data/dan_calibration_summary.txt that is small enough to read at a glance.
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

    let private greek_pattern =
        Regex(@"\b(alpha|beta|gamma|delta|epsilon|zeta|eta|theta|iota|kappa)\b", RegexOptions.IgnoreCase)

    let private numeric_pattern =
        Regex(@"\b(1st|2nd|3rd|4th|5th|6th|7th|8th|9th|10th)\b", RegexOptions.IgnoreCase)

    /// The dan a difficulty name claims, e.g. "Volcanic - Delta - (Marathon)" or "~ Epsilon ~"
    let official_dan (difficulty_name: string) : float option =
        let g = greek_pattern.Match difficulty_name

        if g.Success then
            let name = g.Value.ToLowerInvariant()
            greek |> List.tryPick (fun (candidate, dan) -> if candidate = name then Some dan else None)
        else
            let n = numeric_pattern.Match difficulty_name

            if n.Success then
                Some(
                    float (
                        Int32.Parse(
                            n.Value.Substring(0, n.Value.Length - 2),
                            CultureInfo.InvariantCulture
                        )
                    )
                )
            else
                None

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

    let private od_of (meta: ChartMeta) : float =
        meta.Origins
        |> Seq.tryPick (function
            | ChartOrigin.Osu o -> Some(float o.SourceOD)
            | _ -> None)
        |> Option.defaultValue Adapter.DEFAULT_OD

    /// Per-official-dan medians plus linear fits of dan against each measurement, restricted to the
    /// 4K rice charts the ISOR tables are made for
    let private write_summary
        (path: string)
        (seen: int, written: int, labelled: int)
        (rows: (float * float * float * float * float) array)
        : string array =
        let lines = ResizeArray<string>()

        let add (line: string) = lines.Add line

        add "Interlude dan calibration summary"
        add ""
        add (sprintf "%i charts scanned, %i rated, %i with an official dan in the difficulty name" seen written labelled)
        add (sprintf "%i of those are 4K rice (no holds, MSD available) - the fits below use only those" rows.Length)
        add ""
        add "An official dan is the floor of a one dan wide band: Epsilon covers 15.00 to 15.99."
        add "Each ruler is anchored at the middle of its band, so an average chart labelled Epsilon"
        add "should read 15.50, not 15.00. dev is our dp minus that centre (dan + 0.5) and is the"
        add "number that says whether we run high or low. A band with only a few charts is noisy."
        add ""
        add "dan    n  | med msd | med sr | med choke | med dp |   dev"

        for dan, group in rows |> Array.groupBy (fun (dan, _, _, _, _) -> dan) |> Array.sortBy fst do
            let column (pick: float * float * float * float * float -> float) =
                group |> Array.map pick |> median

            add (
                sprintf
                    "%4.2f %4i | %7.2f | %6.2f | %9.1f | %6.2f | %+5.2f"
                    dan
                    group.Length
                    (column (fun (_, _, _, msd, _) -> msd))
                    (column (fun (_, sr, _, _, _) -> sr))
                    (column (fun (_, _, choke, _, _) -> choke))
                    (column (fun (_, _, _, _, dp) -> dp))
                    (column (fun (_, _, _, _, dp) -> dp) - dan - 0.5)
            )

        add ""

        let report (name: string, pick: float * float * float * float * float -> float) =
            let points = rows |> Array.map (fun (dan, sr, choke, msd, dp) -> (pick (dan, sr, choke, msd, dp), dan))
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

        add ""
        add "fits of official dan against each measurement (lower rms = better single-number predictor):"
        report ("msd", fun (_, _, _, msd, _) -> msd)
        report ("sr", fun (_, sr, _, _, _) -> sr)
        report ("choke", fun (_, _, choke, _, _) -> choke)
        add ""

        if rows.Length > 0 then
            let dev = rows |> Array.map (fun (dan, _, _, _, dp) -> dp - (dan + 0.5))
            let dev_floor = rows |> Array.map (fun (dan, _, _, _, dp) -> dp - dan)

            add (sprintf "our dp minus band centre: mean %+.2f, median %+.2f dan" (Array.average dev) (median dev))

            add (
                sprintf
                    "the same against the band floor: mean %+.2f, median %+.2f - that gap is the band convention, not an error"
                    (Array.average dev_floor)
                    (median dev_floor)
            )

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
        let fit_rows = ResizeArray<float * float * float * float * float>()

        Logging.Info "Dan calibration: %i charts in library" metas.Length

        let writer = new StreamWriter(path, false, UTF8Encoding false)
        writer.AutoFlush <- true

        try
            writer.WriteLine(
                "hash\ttitle\tdifficulty\tkeys\tbpm\tnotes\tlength_s\tofficial_dan\tlabel\tdp\tis_ln\t"
                + "sr\tchoke\tmsd\tdp_sr\tdp_choke\tdp_msd\tw_sr\tw_choke\tw_msd\tfamily\tsk_key\t"
                + "jd\tjump\tln_ratio\thas_msd"
            )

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
                                    |]

                                writer.WriteLine(String.Join("\t", fields))
                                written <- written + 1

                                match official with
                                | Some dan ->
                                    labelled <- labelled + 1

                                    if meta.Keys = 4 && not result.IsLn && d.HasMsd then
                                        fit_rows.Add((dan, d.RawSr, d.ChokeNps, d.MsdOverall, d.FinalDp))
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

        Logging.Info
            "Dan calibration: wrote %i rows (%i with an official dan, %i skipped) to %s"
            written
            labelled
            skipped
            path

        let summary_lines = write_summary summary (seen, written, labelled) (fit_rows.ToArray())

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
