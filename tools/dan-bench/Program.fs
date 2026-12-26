/// dan-bench - scores Prelude's dan calculator against the Leo_Black VSRG benchmark corpus.
///
///   dan-bench <samples dir> <data.csv> [msd.exe path] [results.csv]
///
/// The corpus is LeoBlackMT/VSRG-DanEstimation-Benchmark: `samples/data.csv` holds one row per
/// chart with the dan the community says it is, and `samples/samples.7z` holds the .osu files, whose
/// file names are exactly the `name` column. Rate variants are pre-scaled into the file's timings
/// (verified: a 0.9x chart's notes are the base chart's divided by 0.9), so everything is analysed
/// at 1.00x.
///
/// It also writes `dan-bench-features.csv`: one row per chart with the model's own feature vector,
/// so a model can be fitted offline against exactly the labels this bench scores on.
///
/// Several tuning configurations are scored in one pass over the corpus, so the questions that were
/// previously settled by argument - which side of a divergence from upstream 3.3 is better - become
/// numbers on 1397 labelled charts.
module DanBench.Program

open System
open System.Collections.Generic
open System.IO
open System.Globalization
open System.Text
open Prelude
open Prelude.Charts
open Prelude.Calculator.Dan
open Prelude.Formats.Conversions
open Prelude.Formats.Osu

// ---------------------------------------------------------------------------------------------
// Configurations under test
// ---------------------------------------------------------------------------------------------

/// Every entry differs from `current` in exactly one place
let private variants : (string * IsorTuning) array =
    [|
        // the ISOR model, every block on. This is what ships.
        "current", IsorTuning.Current

        // the boosted residual layer, isolated. Its bench numbers are in-sample (the shipped model
        // is fitted on this corpus), so the honest estimate is the grouped cross-validation in
        // tools/dan-fit/README.md, not the row below.
        "no-boost", { IsorTuning.Current with UseBoost = false }

        // DanOverlay's own ISOR 3.3 configuration, as it ships upstream: their constants, no local
        // tuning, no fitted correction layer. This is what "use their engine instead" means.
        "danoverlay", IsorTuning.Upstream

        // the three ridge blocks the model declares, isolated
        "no-p2", { IsorTuning.Current with UseP2 = false }
        "no-anchors", { IsorTuning.Current with UseAnchors = false }
        "anchors-low-only", { IsorTuning.Current with AnchorMaxCenter = 16.0 }
    |]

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
        Features: float array
        Boost: float
    }

type private Metrics =
    {
        N: int
        Mae: float
        Rmse: float
        Exact: float
        Close: float
        Bias: float
        /// whole-tier agreement: the dan the app would display, against the label's own tier. The
        /// within-a-fifth rate can be won by matching a corpus's sub-tier convention while putting
        /// every chart on a tier boundary, which is a regression in the app - `testing31` did
        /// exactly that on the REFORM library (74.6% -> 54.9%). This is the number that governs the
        /// display, so it is printed beside the others.
        Tier: float
    }

let private metrics (samples: Sample array) : Metrics =
    if samples.Length = 0 then
        { N = 0; Mae = nan; Rmse = nan; Exact = nan; Close = nan; Bias = nan; Tier = nan }
    else
        let d = samples |> Array.map (fun s -> s.Got - s.Expected)

        {
            N = samples.Length
            Mae = d |> Array.averageBy abs
            Rmse = sqrt (d |> Array.averageBy (fun x -> x * x))
            Exact = d |> Array.filter (fun x -> abs x <= 0.20) |> Array.length |> fun n -> 100.0 * float n / float samples.Length
            Close = d |> Array.filter (fun x -> abs x <= 0.50) |> Array.length |> fun n -> 100.0 * float n / float samples.Length
            Bias = Array.average d
            Tier =
                100.0
                * float (samples |> Array.filter (fun s -> floor s.Got = floor s.Expected) |> Array.length)
                / float samples.Length
        }

let private line (label: string) (samples: Sample array) : string =
    let m = metrics samples

    if m.N = 0 then
        sprintf "%-34s (none)" label
    else
        sprintf
            "%-34s n=%-5i MAE %.4f  RMSE %.4f  exact %5.1f%%  close %5.1f%%  tier %5.1f%%  bias %+.3f"
            label
            m.N
            m.Mae
            m.Rmse
            m.Exact
            m.Close
            m.Tier
            m.Bias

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
        | None -> printfn "msd.exe: not given (available: %b) - MSD opinion will be missing" (Msd.is_available ())

        let labels = parse_labels data_csv
        printfn "labels: %i" labels.Count

        let options =
            {
                AssetMode = AssetMode.Link
                EtternaPackName = None
                ChangedAfter = None
                PackName = "dan-bench"
            }

        let files =
            System.IO.Directory.GetFiles(samples_dir, "*.osu", System.IO.SearchOption.AllDirectories)
            |> Array.sort

        printfn "chart files: %i" files.Length
        printfn "variants: %s" (variants |> Array.map fst |> String.concat ", ")

        let results = variants |> Array.map (fun _ -> ResizeArray<Sample>())
        let mutable seen = 0
        let mutable skipped_parse = 0
        let mutable skipped_convert = 0
        let mutable skipped_analysis = 0
        let mutable unlabelled = 0
        let sw = Diagnostics.Stopwatch.StartNew()

        for file in files do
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
                        let note_data = chart.ToNoteData()
                        let od = float beatmap.Difficulty.OverallDifficulty
                        let bpm = dominant_bpm chart

                        for vi in 0 .. variants.Length - 1 do
                            Isor.set_tuning (snd variants.[vi])

                            match DanCalc.analyze(1.0f<rate>, note_data, bpm, od) with
                            | None -> if vi = 0 then skipped_analysis <- skipped_analysis + 1
                            | Some result ->
                                let debug = result.Debug

                                results.[vi].Add(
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
                                        Features = (match debug with Some d -> d.RidgeFeatures | None -> [||])
                                        Boost = (match debug with Some d -> d.BoostCorr | None -> 0.0)
                                    }
                                )

                if seen % 100 = 0 then
                    printfn "  %i/%i charts (%is)" seen labels.Count (int sw.Elapsed.TotalSeconds)

        Isor.set_tuning IsorTuning.Current

        let all = results |> Array.map (fun r -> r.ToArray())

        // The model's own feature vector per chart, so a model can be fitted offline against the
        // same labels this bench scores on. Workflow logs and artifacts are not readable from an
        // agent, so the workflow commits this file back to the branch instead.
        let feat_csv = "dan-bench-features.csv"

        (try
            let width =
                all.[0] |> Array.map (fun s -> s.Features.Length) |> Array.max

            use w = new StreamWriter(feat_csv, false, UTF8Encoding false)
            let sb = StringBuilder()

            sb.Append("name,expected,pattern,got,boost") |> ignore

            for i in 0 .. width - 1 do
                sb.Append(",f").Append(i) |> ignore

            w.WriteLine(sb.ToString())

            for s in all.[0] do
                let sb = StringBuilder()
                sb.Append('"').Append(s.Name.Replace("\"", "\"\"")).Append('"').Append(',').Append(s.Expected.ToString("F2", CultureInfo.InvariantCulture)).Append(',') |> ignore
                sb.Append('"').Append(s.Pattern).Append('"').Append(',') |> ignore
                sb.Append((s.Got - s.Boost).ToString("F2", CultureInfo.InvariantCulture)).Append(',') |> ignore
                sb.Append(s.Boost.ToString("F3", CultureInfo.InvariantCulture)) |> ignore

                for i in 0 .. width - 1 do
                    let v = if i < s.Features.Length then s.Features.[i] else 0.0
                    sb.Append(',').Append(v.ToString("F4", CultureInfo.InvariantCulture)) |> ignore

                w.WriteLine(sb.ToString())

            printfn "feature dump: %s (%i rows x %i features)" feat_csv all.[0].Length width
         with e ->
             printfn "feature dump failed: %s" e.Message)
        printfn ""
        printfn "=== dan-bench: Prelude dan calculator vs Leo_Black corpus ==="
        printfn "labelled %i, labelled+parsed %i, skipped (parse %i, convert %i, analysis %i), unlabelled files %i, %.0fs"
            labels.Count (all.[0].Length) skipped_parse skipped_convert skipped_analysis unlabelled sw.Elapsed.TotalSeconds
        printfn ""

        printfn "every configuration, scored the same way:"
        printfn ""

        for vi in 0 .. variants.Length - 1 do
            let name = fst variants.[vi]
            let samples = all.[vi]
            printfn "%s" (line (name + " 11-17") (samples |> Array.filter (fun s -> s.Expected >= 11.0 && s.Expected <= 17.0)))
            printfn "%s" (line "" (samples |> Array.filter (fun s -> s.Expected >= 13.0 && s.Expected < 16.0)))
            printfn "%s" (line "" samples)
            printfn ""

        printfn "ranking by MAE, tiers 11-17:"

        all
        |> Array.mapi (fun vi s ->
            let subset = s |> Array.filter (fun x -> x.Expected >= 11.0 && x.Expected <= 17.0)
            fst variants.[vi], metrics subset)
        |> Array.sortBy (fun (_, m) -> m.Mae)
        |> Array.iter (fun (name, m) ->
            printfn "  %-18s MAE %.4f  exact %5.1f%%  bias %+.3f" name m.Mae m.Exact m.Bias)

        printfn ""

        let best_index =
            all
            |> Array.mapi (fun vi s -> vi, metrics (s |> Array.filter (fun x -> x.Expected >= 11.0 && x.Expected <= 17.0)))
            |> Array.minBy (fun (_, m) -> m.Mae)
            |> fst

        let current = all.[0]
        printfn "per tier, configuration 'current':"

        for tier in 1 .. 18 do
            let group = current |> Array.filter (fun s -> int (floor s.Expected) = tier)
            if group.Length > 0 then printfn "  %s" (line (sprintf "%i" tier) group)

        printfn ""
        printfn "per pattern, configuration 'current':"

        for pattern in current |> Array.map (fun s -> s.Pattern) |> Array.distinct |> Array.sort do
            if pattern <> "" then
                printfn "  %s" (line pattern (current |> Array.filter (fun s -> s.Pattern = pattern)))

        printfn ""
        printfn "worst 12 misses, configuration '%s':" (fst variants.[best_index])

        for s in
            all.[best_index]
            |> Array.sortByDescending (fun s -> abs (s.Got - s.Expected))
            |> Array.truncate 12 do
            printfn "  %+5.2f  expected %5.2f got %5.2f  %-9s %-9s %s" (s.Got - s.Expected) s.Expected s.Got s.Pattern s.SkKey s.Name

        let sb = StringBuilder()
        sb.AppendLine("name,expected,got,delta,pattern,family,sk_key,sr,choke,msd,has_msd") |> ignore

        for s in current |> Array.sortBy (fun s -> s.Name) do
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
        printfn "wrote %s ('current' only)" results_csv
        0
