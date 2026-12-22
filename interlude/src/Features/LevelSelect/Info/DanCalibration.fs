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
/// guesses. One row per chart in Data/dan_calibration.tsv, written on a background thread.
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

    let private clean (text: string) : string =
        text.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ')

    let private num (x: float) : string = x.ToString("0.####", CultureInfo.InvariantCulture)

    let private od_of (meta: ChartMeta) : float =
        meta.Origins
        |> Seq.tryPick (function
            | ChartOrigin.Osu o -> Some(float o.SourceOD)
            | _ -> None)
        |> Option.defaultValue Adapter.DEFAULT_OD

    let private scan () : unit =
        let rate = 1.0f<rate>
        let metas = Content.Charts.Entries |> Seq.toArray
        let path = file_path ()

        Logging.Info "Dan calibration: %i charts in library" metas.Length
        let mutable seen = 0
        let mutable written = 0
        let mutable labelled = 0
        let mutable skipped = 0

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
                                if official.IsSome then labelled <- labelled + 1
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

        GameThread.defer (fun () ->
            Notifications.action_feedback(Icons.BAR_CHART, %"dancalc.calibration.finished", path))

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
