/// dan-bench - scores Prelude's dan calculator against the Leo_Black VSRG benchmark corpus.
///
///   dan-bench <samples dir> <data.csv> [msd.exe path] [results.csv]
///
/// The corpus is LeoBlackMT/VSRG-DanEstimation-Benchmark: `samples/data.csv` holds one row per
/// chart with the dan the community says it is, and `samples/samples.7z` holds the .osu files, whose
/// file names are exactly the `name` column. Rate variants are pre-scaled into the file's timings
/// (verified: a 0.9x chart's notes are the base chart's divided by 0.9), so everything is analysed
/// at 1.00x.
module DanBench.Program

open System
open System.Collections.Generic
open System.Globalization
open System.Text
open Prelude
open Prelude.Charts
open Prelude.Calculator.Dan
open Prelude.Formats.Conversions
open Prelude.Formats.Osu

// ---------------------------------------------------------------------------------------------
// Inputs
// ---------------------------------------------------------------------------------------------

type Label =
    {
        Expected: float
        Pattern: string
        SubPattern: string
    }

/// Minimal RFC4180-ish reader: the corpus has quoted fields containing commas
let private read_csv (path: string) : string list array =
    let lines = System.IO.File.ReadAllLines path
    let rows = ResizeArray<string list>()

    for line in lines do
        let fields = ResizeArray<string>()
        let sb = StringBuilder()
        let mutable quoted = false

        for c in line do
            match c, quoted with
            | '"', true -> quoted <- false
            | '"', false -> quoted <- true
            | ',', false ->
                fields.Add(sb.ToString())
                sb.Clear() |> ignore
            | _ -> sb.Append c |> ignore

        fields.Add(sb.ToString())
        rows.Add(List.ofSeq fields)

    rows.ToArray()

let private parse_labels (path: string) : Dictionary<string, Label> =
    let rows = read_csv path
    let labels = Dictionary<string, Label>()

    if rows.Length > 0 then
        let header = rows.[0]

        let column (name: string) =
            header
            |> List.mapi (fun i h -> i, h.Trim())
            |> List.tryPick (fun (i, h) -> if h = name then Some i else None)

        match column "name", column "expected" with
        | Some name_i, Some expected_i ->
            for row in rows |> Array.skip 1 do
                let at (i: int) = if i < row.Length then row.[i].Trim() else ""

                match Double.TryParse(at expected_i, NumberStyles.Float, CultureInfo.InvariantCulture) with
                | true, expected ->
                    let name = at name_i

                    if name <> "" && not (labels.ContainsKey name) then
                        labels.[name] <-
                            {
                                Expected = expected
                                Pattern = (match column "pattern" with Some i -> at i | None -> "")
                                SubPattern = (match column "subPattern" with Some i -> at i | None -> "")
                            }
                | _ -> ()
        | _ -> failwithf "data.csv is missing the name/expected columns"

    labels

/// The BPM the calculator wants is the chart's dominant one, in beats per minute
let private dominant_bpm (chart: Chart) : float =
    if chart.BPM.Length = 0 then
        180.0
    else
        let counts = Dictionary<float32<ms / beat>, int>()

        for item in chart.BPM do
            let key = item.Data.MsPerBeat
            counts.[key] <- (match counts.TryGetValue key with
                             | true, c -> c + 1
                             | _ -> 1)

        let best = counts |> Seq.maxBy (fun kv -> kv.Value)
        let ms_per_beat = best.Key / 1.0f<ms / beat>
        60000.0 / float ms_per_beat

// ---------------------------------------------------------------------------------------------
// Metrics
// ---------------------------------------------------------------------------------------------

type private Sample =
    {
        Name: string
        Expected: float
        Got: float
        Pattern: string
        Family: string
        SkKey: string
        Sr: float
        Choke: float
        Msd: float
        HasMsd: bool
    }

let private summarize (label: string) (samples: Sample seq) : string =
    let a = samples |> Seq.toArray

    if a.Length = 0 then
        sprintf "%-14s (none)" label
    else
        let d = a |> Array.map (fun s -> s.Got - s.Expected)
        let mae = d |> Array.averageBy abs
        let rmse = sqrt (d |> Array.averageBy (fun x -> x * x))
        let exact = d |> Array.filter (fun x -> abs x <= 0.20) |> Array.length |> fun n -> 100.0 * float n / float a.Length
        let close = d |> Array.filter (fun x -> abs x <= 0.50) |> Array.length |> fun n -> 100.0 * float n / float a.Length
        let bias = Array.average d

        sprintf
            "%-14s n=%-5i MAE %.4f  RMSE %.4f  exact %5.1f%%  close %5.1f%%  bias %+.3f"
            label
            a.Length
            mae
            rmse
            exact
            close
            bias

// ---------------------------------------------------------------------------------------------
// Main
// ---------------------------------------------------------------------------------------------

[<EntryPoint>]
let main (argv: string array) : int =
    if argv.Length < 2 then
        eprintfn "usage: dan-bench <samples dir> <data.csv> [msd.exe] [results.csv]"
        2
    else
        let samples_dir = argv.[0]
        let data_csv = argv.[1]
        let msd_exe = if argv.Length > 2 && argv.[2] <> "" then Some argv.[2] else None
        let results_csv = if argv.Length > 3 then argv.[3] else "dan-bench-results.csv"

        match msd_exe with
        | Some path ->
            Msd.configure path
            printfn "msd.exe: %s (available: %b)" path (Msd.is_available ())
        | None ->
            printfn "msd.exe: not given (available: %b) - MSD opinion will be missing" (Msd.is_available ())

        let labels = parse_labels data_csv
        printfn "labels: %i" labels.Count

        let options =
            {
                AssetMode = AssetMode.Link
                EtternaPackName = None
                ChangedAfter = None
                PackName = "dan-bench"
            }

        let files = System.IO.Directory.GetFiles(samples_dir, "*.osu", System.IO.SearchOption.AllDirectories)
        printfn "chart files: %i" files.Length

        let samples = ResizeArray<Sample>()
        let mutable skipped_parse = 0
        let mutable skipped_convert = 0
        let mutable skipped_analysis = 0
        let mutable unlabelled = 0
        let mutable seen = 0
        let sw = System.Diagnostics.Stopwatch.StartNew()

        for file in files |> Array.sort do
            let name = System.IO.Path.GetFileNameWithoutExtension file

            match labels.TryGetValue name with
            | false, _ -> unlabelled <- unlabelled + 1
            | true, label ->
                seen <- seen + 1

                match Beatmap.TryReadFromFile file with
                | Error _ -> skipped_parse <- skipped_parse + 1
                | Ok beatmap ->
                    let ctx = { Options = options; OriginalPath = file }

                    match OsuConverter.convert beatmap ctx with
                    | Error _ -> skipped_convert <- skipped_convert + 1
                    | Ok imported ->
                        let chart = imported.Chart
                        let od = float beatmap.Difficulty.OverallDifficulty

                        match DanCalc.analyze(1.0f<rate>, chart.ToNoteData(), dominant_bpm chart, od) with
                        | None -> skipped_analysis <- skipped_analysis + 1
                        | Some result ->
                            let debug = result.Debug

                            samples.Add(
                                {
                                    Name = name
                                    Expected = label.Expected
                                    Got = result.Dp
                                    Pattern = label.Pattern
                                    Family = (match debug with Some d -> d.Family | None -> "")
                                    SkKey = (match debug with Some d -> d.SkKey | None -> "")
                                    Sr = (match debug with Some d -> d.RawSr | None -> 0.0)
                                    Choke = (match debug with Some d -> d.ChokeNps | None -> 0.0)
                                    Msd = (match debug with Some d -> d.MsdOverall | None -> 0.0)
                                    HasMsd = (match debug with Some d -> d.HasMsd | None -> false)
                                }
                            )

                if seen % 100 = 0 then
                    printfn "  %i/%i analysed (%is)" samples.Count labels.Count (int sw.Elapsed.TotalSeconds)

        let all = samples.ToArray()
        printfn ""
        printfn "=== dan-bench: Prelude dan calculator vs Leo_Black corpus ==="
        printfn "labelled %i, analysed %i, skipped (parse %i, convert %i, analysis %i), unlabelled files %i, %.1fs"
            labels.Count all.Length skipped_parse skipped_convert skipped_analysis unlabelled sw.Elapsed.TotalSeconds
        printfn "coverage %.1f%% of labelled charts" (100.0 * float all.Length / float labels.Count)
        printfn ""

        let with_msd = all |> Array.filter (fun s -> s.HasMsd)
        printfn "msd opinion present on %i/%i charts" with_msd.Length all.Length
        printfn ""

        printfn "%s" (summarize "all" all)
        printfn "%s" (summarize "11.0-17.0" (all |> Array.filter (fun s -> s.Expected >= 11.0 && s.Expected <= 17.0)))
        printfn "%s" (summarize "13.0-15.0" (all |> Array.filter (fun s -> s.Expected >= 13.0 && s.Expected < 16.0)))
        printfn ""

        printfn "per tier:"
        for tier in 1 .. 18 do
            let group = all |> Array.filter (fun s -> int (floor s.Expected) = tier)
            if group.Length > 0 then
                printfn "%s" (summarize (sprintf "%i" tier) group)
        printfn ""

        let patterns = all |> Array.map (fun s -> s.Pattern) |> Array.distinct |> Array.filter (fun p -> p <> "")

        if patterns.Length > 1 then
            printfn "per pattern (corpus label):"
            for pattern in patterns |> Array.sort do
                printfn "%s" (summarize pattern (all |> Array.filter (fun s -> s.Pattern = pattern)))
            printfn ""

        printfn "per skillset key our classifier picked:"

        for key in all |> Array.map (fun s -> s.SkKey) |> Array.distinct |> Array.sort do
            if key <> "" then
                printfn "%s" (summarize key (all |> Array.filter (fun s -> s.SkKey = key)))
        printfn ""

        let worst =
            all
            |> Array.sortByDescending (fun s -> abs (s.Got - s.Expected))
            |> Array.truncate 15

        printfn "15 worst misses:"
        for s in worst do
            printfn "  %+5.2f  expected %5.2f got %5.2f  %-10s %-9s %s" (s.Got - s.Expected) s.Expected s.Got s.Pattern s.SkKey s.Name

        let sb = StringBuilder()
        sb.AppendLine("name,expected,got,delta,pattern,family,sk_key,sr,choke,msd,has_msd") |> ignore

        for s in all |> Array.sortBy (fun s -> s.Name) do
            sb.AppendLine(
                String.Join(
                    ",",
                    [|
                        "\"" + s.Name.Replace("\"", "\"\"") + "\""
                        s.Expected.ToString("0.###", CultureInfo.InvariantCulture)
                        s.Got.ToString("0.###", CultureInfo.InvariantCulture)
                        (s.Got - s.Expected).ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture)
                        s.Pattern
                        s.Family
                        s.SkKey
                        s.Sr.ToString("0.###", CultureInfo.InvariantCulture)
                        s.Choke.ToString("0.#", CultureInfo.InvariantCulture)
                        s.Msd.ToString("0.###", CultureInfo.InvariantCulture)
                        (if s.HasMsd then "1" else "0")
                    |]
                )
            )
            |> ignore

        System.IO.File.WriteAllText(results_csv, sb.ToString())
        printfn ""
        printfn "wrote %s" results_csv
        0
