namespace Interlude.Features.LevelSelect

open System
open System.Diagnostics
open System.IO
open System.Text
open System.Text.Json
open Prelude
open Prelude.Charts

[<CLIMutable>]
type MinaCalcScores =
    { Overall: float32
      SsrOverall: float32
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

    let private locate_bridge () =
        let configured = Environment.GetEnvironmentVariable("INTERLUDE_MINACALC_BRIDGE")
        let candidates =
            [| configured
               Path.Combine(AppContext.BaseDirectory, "MinaCalc", "interlude-minacalc-bridge.exe")
               Path.Combine(AppContext.BaseDirectory, "MinaCalc", "interlude-minacalc-bridge") |]
            |> Array.choose Option.ofObj
        candidates |> Array.tryFind File.Exists

    let private scores_from_json (output: string) =
        use doc = JsonDocument.Parse(output)
        let root = doc.RootElement
        let error = root.GetProperty("error")
        if error.ValueKind <> JsonValueKind.Null then
            Error(error.GetString())
        else
            Ok
                { Overall = root.GetProperty("overall").GetSingle()
                  SsrOverall = root.GetProperty("ssr_overall").GetSingle()
                  Stream = root.GetProperty("stream").GetSingle()
                  Jumpstream = root.GetProperty("jumpstream").GetSingle()
                  Handstream = root.GetProperty("handstream").GetSingle()
                  Stamina = root.GetProperty("stamina").GetSingle()
                  Jackspeed = root.GetProperty("jackspeed").GetSingle()
                  Chordjack = root.GetProperty("chordjack").GetSingle()
                  Technical = root.GetProperty("technical").GetSingle()
                  Error = null }

    let calculate (rate: Rate) (chart: NoteData) (score_goal: float) : MinaCalcScores option =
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
        | keys, None ->
            diagnostic (sprintf "bridge not found; keys=%i env=%s base=%s" keys (Environment.GetEnvironmentVariable("INTERLUDE_MINACALC_BRIDGE")) AppContext.BaseDirectory)
            None
        | keys, _ ->
            diagnostic (sprintf "unsupported key count=%i" keys)
            None
