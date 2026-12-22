namespace Interlude.Features.LevelSelect

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Text.Json
open Percyqaz.Common
open Prelude
open Prelude.Charts
open Prelude.Calculator.Dan

[<CLIMutable>]
type MinaCalcScores =
    { Overall: float32
      SsrOverall: float32
      /// The per-skillset SSRs of a score - what Etterna aggregates into player ratings. Zero when
      /// the bridge in use predates them
      SsrStream: float32
      SsrJumpstream: float32
      SsrHandstream: float32
      SsrStamina: float32
      SsrJackspeed: float32
      SsrChordjack: float32
      SsrTechnical: float32
      Stream: float32
      Jumpstream: float32
      Handstream: float32
      Stamina: float32
      Jackspeed: float32
      Chordjack: float32
      Technical: float32
      Error: string }

module MinaCalcRating =
    let private diagnostic (message: string) =
        try File.AppendAllText(Path.Combine(Path.GetTempPath(), "Interlude-MinaCalc.log"), message + Environment.NewLine)
        with _ -> ()

    let private BRIDGE_NAME =
        if OperatingSystem.IsWindows() then
            "interlude-minacalc-bridge.exe"
        else
            "interlude-minacalc-bridge"

    /// Walks up the folder tree looking for a Rust build of the bridge, so that a dev build of the
    /// game (interlude/src/bin/Debug/...) picks up tools/minacalc-bridge/target/... without copying anything
    let private from_source_tree (start: string) : string seq =
        seq {
            let mutable dir = DirectoryInfo start

            for _ in 1..8 do
                match dir.Parent with
                | null -> ()
                | parent ->
                    dir <- parent

                    for configuration in [ "release"; "debug" ] do
                        yield
                            Path.Combine(
                                parent.FullName,
                                "tools",
                                "minacalc-bridge",
                                "target",
                                configuration,
                                BRIDGE_NAME
                            )

                    // a MinaCalc folder at the root of the source tree, e.g. extracted from a release ZIP
                    yield Path.Combine(parent.FullName, "MinaCalc", BRIDGE_NAME)
        }

    /// Every location the bridge executable may live, in priority order
    let private candidate_paths () : string array =
        seq {
            match Environment.GetEnvironmentVariable("INTERLUDE_MINACALC_BRIDGE") with
            | null
            | "" -> ()
            | configured -> yield configured

            // Next to the game executable - this is how release packages ship it
            yield Path.Combine(AppContext.BaseDirectory, "MinaCalc", "interlude-minacalc-bridge.exe")
            yield Path.Combine(AppContext.BaseDirectory, "MinaCalc", "interlude-minacalc-bridge")
            yield Path.Combine(AppContext.BaseDirectory, BRIDGE_NAME)

            // A rust build inside the source tree - this is how debug builds find it
            yield! from_source_tree AppContext.BaseDirectory
            yield! from_source_tree Environment.CurrentDirectory
        }
        |> Seq.distinct
        |> Seq.toArray

    let mutable private missing_bridge_reported = false

    let private locate_bridge () : string option =
        match candidate_paths () |> Array.tryFind File.Exists with
        | Some path -> Some path
        | None ->
            if not missing_bridge_reported then
                missing_bridge_reported <- true

                let message =
                    String.Join(
                        "\n  ",
                        Array.append [| "MinaCalc bridge executable not found - falling back to DanCalc msd.exe for MSD (SSR unavailable)." |] (candidate_paths ())
                    )

                Logging.Warn
                    "%s\nBuild it with: cargo build --release --manifest-path tools/minacalc-bridge/Cargo.toml\nOr copy the MinaCalc folder from a release ZIP next to the game, or set INTERLUDE_MINACALC_BRIDGE"
                    message

                diagnostic message

            None

    /// A number from the bridge's reply, or zero when the bridge that answered is too old to send it
    let private number (root: JsonElement) (name: string) : float32 =
        match root.TryGetProperty name with
        | true, value when value.ValueKind = JsonValueKind.Number -> value.GetSingle()
        | _ -> 0.0f

    let private scores_from_json (output: string) =
        use doc = JsonDocument.Parse(output)
        let root = doc.RootElement
        let error = root.GetProperty("error")
        if error.ValueKind <> JsonValueKind.Null then
            Error(error.GetString())
        else
            Ok
                { Overall = number root "overall"
                  SsrOverall = number root "ssr_overall"
                  SsrStream = number root "ssr_stream"
                  SsrJumpstream = number root "ssr_jumpstream"
                  SsrHandstream = number root "ssr_handstream"
                  SsrStamina = number root "ssr_stamina"
                  SsrJackspeed = number root "ssr_jackspeed"
                  SsrChordjack = number root "ssr_chordjack"
                  SsrTechnical = number root "ssr_technical"
                  Stream = number root "stream"
                  Jumpstream = number root "jumpstream"
                  Handstream = number root "handstream"
                  Stamina = number root "stamina"
                  Jackspeed = number root "jackspeed"
                  Chordjack = number root "chordjack"
                  Technical = number root "technical"
                  Error = null }

    /// MSD is rated at the chart's own rate (the rate can be given separately for SSR, which Etterna
    /// rates at the rate the score was played at) - pass the same rate twice for a single rating
    let calculate_at (rate: Rate) (ssr_rate: Rate) (chart: NoteData) (score_goal: float) : MinaCalcScores option =
        match chart.Keys, locate_bridge() with
        | (4 | 6 | 7), Some executable ->
            try
                let rows =
                    chart.Notes
                    |> Array.choose (fun row ->
                        let mutable mask = 0u
                        for key = 0 to chart.Keys - 1 do
                            match row.Data.[key] with
                            | NoteType.NORMAL | NoteType.HOLDHEAD -> mask <- mask ||| (1u <<< key)
                            | _ -> ()
                        if mask = 0u then None
                        else Some(mask, float (row.Time / 1000.0f<ms>)))

                if rows.Length = 0 then None
                else
                    use stream = new MemoryStream()
                    use writer = new Utf8JsonWriter(stream)
                    writer.WriteStartObject()
                    writer.WriteNumber("keys", chart.Keys)
                    writer.WriteNumber("rate", float (rate / 1.0f<rate>))
                    writer.WriteNumber("score_goal", max 0.0 (min 1.0 score_goal))
                    writer.WriteNumber("ssr_rate", float (ssr_rate / 1.0f<rate>))
                    writer.WriteStartArray("notes")
                    let first_note_time = rows |> Array.minBy snd |> snd
                    for mask, row_time in rows do
                        writer.WriteStartObject()
                        writer.WriteNumber("notes", mask)
                        writer.WriteNumber("row_time", row_time - first_note_time)
                        writer.WriteEndObject()
                    writer.WriteEndArray()
                    writer.WriteEndObject()
                    writer.Flush()
                    let json = Encoding.UTF8.GetString(stream.ToArray())

                    use proc = new Process()
                    proc.StartInfo <- ProcessStartInfo(
                        FileName = executable,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true)
                    if not (proc.Start()) then None
                    else
                        proc.StandardInput.WriteLine(json)
                        proc.StandardInput.Close()
                        let output = proc.StandardOutput.ReadToEnd()
                        let stderr = proc.StandardError.ReadToEnd()
                        proc.WaitForExit()
                        if proc.ExitCode <> 0 || String.IsNullOrWhiteSpace output then
                            diagnostic (sprintf "bridge exit=%i stderr=%s output=%s" proc.ExitCode stderr output)
                            None
                        else
                            match scores_from_json output with
                            | Ok scores -> Some scores
                            | Error message ->
                                diagnostic (sprintf "bridge returned error: %s" message)
                                None
            with ex ->
                diagnostic (sprintf "exception: %s" (ex.ToString()))
                None
        | _, None ->
            // locate_bridge has already explained why, once
            None
        | keys, _ ->
            diagnostic (sprintf "unsupported key count=%i" keys)
            None

    /// Chart MSD from the bundled DanCalc msd.exe, which ships with every build.
    /// Used as a fallback when the MinaCalc bridge is not available, so MSD keeps working without it.
    /// (MinaCalc's own msd.exe only answers for 4K and 7K charts)
    let calculate_overall_msd_fallback (rate: Rate) (chart: NoteData) : float32 option =
        try
            Msd.calculate (rate, chart)
            |> Option.map (fun scores ->
                let overall =
                    if scores.Overall > 0.0 then
                        scores.Overall
                    else
                        Msd.overall_msd scores

                float32 overall
            )
        with _ ->
            None

    /// Both ratings at one rate
    let calculate (rate: Rate) (chart: NoteData) (score_goal: float) : MinaCalcScores option =
        calculate_at rate rate chart score_goal

    /// The SSRs of one score as an array - overall first, then the seven skillsets in
    /// `PlayerRating.SKILLSETS` order. This is what Etterna aggregates to get player ratings
    let calculate_ssr (rate: Rate) (chart: NoteData) (score_goal: float) : float32 array option =
        calculate rate chart score_goal
        |> Option.map (fun scores ->
            [|
                scores.SsrOverall
                scores.SsrStream
                scores.SsrJumpstream
                scores.SsrHandstream
                scores.SsrStamina
                scores.SsrJackspeed
                scores.SsrChordjack
                scores.SsrTechnical
            |]
        )

    /// Chart MSD from the bridge, falling back to the bundled DanCalc msd.exe
    let calculate_overall_msd (rate: Rate) (chart: NoteData) : float32 option =
        match calculate rate chart 0.93 with
        | Some scores -> Some scores.Overall
        | None -> calculate_overall_msd_fallback rate chart
