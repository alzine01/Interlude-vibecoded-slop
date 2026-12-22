namespace Interlude.Features.Stats

open System
open System.Collections.Generic
open System.Globalization
open System.IO
open System.Threading
open Percyqaz.Common
open Prelude
open Prelude.Charts
open Prelude.Data.UserDatabase
open Prelude.Gameplay.Replays
open Prelude.Gameplay.Rulesets
open Prelude.Gameplay.Scoring
open Prelude.Mods
open Interlude.Content
open Interlude.Features.LevelSelect

/// Etterna's player ratings, ported from `ScoreManager::CalcPlayerRating` and MinaCalc's
/// `aggregate_skill`. Every skillset rating is an aggregation of the skillset SSRs of your scores,
/// and the overall rating is simply the average of the seven.
///
/// The aggregation itself is a binary search for the rating `r` at which the curve-weighted sum of
/// your SSRs stops outgrowing `2 ^ (r / 10)`. In practice that means a handful of strong scores
/// carry the rating while a long tail of weaker ones barely moves it - which is why the number is
/// far more generous than any single score's SSR.
module PlayerRating =

    let SKILLSETS =
        [| "Stream"; "Jumpstream"; "Handstream"; "Stamina"; "Jackspeed"; "Chordjack"; "Technical" |]

    /// How many scores are kept per skillset, to show what the ratings are made of
    let TOP_SCORES = 50

    /// One score's contribution - `Values` is its overall SSR followed by its seven skillset SSRs,
    /// in `SKILLSETS` order
    type ScoreRating =
        {
            ChartId: string
            Timestamp: int64
            Title: string
            DifficultyName: string
            Rate: float32
            Values: float32 array
        }

    type State =
        {
            Skillsets: float32 array
            Overall: float32
            /// Scores rated so far, out of how many there are to rate
            Done: int
            Total: int
            /// How many charts and scores the ratings are based on
            Charts: int
            Scores: int
            Complete: bool
            /// True when some scores couldn't be rated because the MinaCalc bridge isn't there
            NoBridge: bool
            /// The scores behind each rating, strongest first - index 0 is the overall rating,
            /// 1 to 7 are the skillsets in `SKILLSETS` order
            TopScores: ScoreRating array array
        }

    let empty_tops () : ScoreRating array array = Array.init 8 (fun _ -> [||])

    /// The complementary error function, by the Chebyshev expansion MinaCalc's maths ends up needing.
    /// .NET's `Math` has no `Erfc`, and this agrees with the real one to within 2e-14.
    let private erfc (x: float) : float =
        let coefficients =
            [|
                -1.3026537197817094
                6.4196979235649026e-1
                1.9476473204185836e-2
                -9.561514786808631e-3
                -9.46595344482036e-4
                3.66839497852761e-4
                4.2523324806907e-5
                -2.0278578112534e-5
                -1.624290004647e-6
                1.303655835580e-6
                1.5626441722e-8
                -8.5238095915e-8
                6.529054439e-9
                5.059343495e-9
                -9.91364156e-10
                -2.27365122e-10
                9.6467911e-11
                2.394038e-12
                -6.886027e-12
                8.94487e-13
                3.13092e-13
                -1.12708e-13
                3.81e-16
                7.106e-15
                -1.523e-15
                -9.4e-17
                1.21e-16
                -2.8e-17
            |]

        let z = abs x
        let t = 2.0 / (2.0 + z)
        let ty = 4.0 * t - 2.0
        let mutable d = 0.0
        let mutable dd = 0.0

        for j in coefficients.Length - 1 .. -1 .. 1 do
            let tmp = d
            d <- ty * d - dd + coefficients.[j]
            dd <- tmp

        let result = t * Math.Exp(-z * z + 0.5 * (coefficients.[0] + ty * d) - dd)
        if x >= 0.0 then result else 2.0 - result

    /// MinaCalc's `aggregate_skill`, unchanged: `values` must be sorted, the two multipliers are the
    /// constants Etterna passes for skillset ratings (0.1 and 1.05)
    let aggregate_skill (values: float32 array) (delta_multiplier: double) (result_multiplier: float32) : float32 =
        let mutable rating = 0.0
        let mutable resolution = 10.24

        for _ in 1 .. 11 do
            let mutable sum = 0.0
            let mutable searching = true

            while searching do
                rating <- rating + resolution
                sum <- 0.0

                for value in values do
                    sum <- sum + max 0.0 (2.0 / erfc (delta_multiplier * (float value - rating)) - 2.0)

                searching <- Math.Pow(2.0, rating * 0.1) < sum

            rating <- rating - resolution
            resolution <- resolution / 2.0

        rating <- rating + resolution * 2.0
        float32 (rating * float result_multiplier)

    let private aggregate (values: seq<float32>) : float32 =
        let sorted = values |> Seq.toArray |> Array.sort
        aggregate_skill sorted 0.1 (1.05f) |> min 100.0f |> max 0.0f

    let mutable private state: State option = None
    let mutable private running = false
    let private state_lock = obj ()

    let current () : State option = lock state_lock (fun () -> state)

    // Rating a score means running MinaCalc over it, which is far too slow to repeat every time this
    // page is opened - so the ratings are cached, one line per score:
    // `chart_id timestamp overall ssr ssr ssr ssr ssr ssr ssr`
    let private cache_path = Path.Combine(get_game_folder "Data", "player_ratings.txt")
    let private ssr_cache = Dictionary<string, float32 array>()
    let mutable private cache_loaded = false
    let mutable private cache_dirty = false

    let private cache_key (chart_id: string) (timestamp: int64) : string = chart_id + "|" + string timestamp

    let private load_cache () : unit =
        if not cache_loaded then
            cache_loaded <- true

            try
                if File.Exists cache_path then
                    for line in File.ReadAllLines cache_path do
                        let parts = line.Split(' ')

                        if parts.Length = 10 then
                            let values = Array.zeroCreate<float32> 8
                            let mutable valid = true

                            for i in 0 .. 7 do
                                match Single.TryParse(parts.[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture) with
                                | true, value -> values.[i] <- value
                                | _ -> valid <- false

                            if valid then
                                ssr_cache.[parts.[0] + "|" + parts.[1]] <- values

                    Logging.Debug "Loaded %i cached score ratings" ssr_cache.Count
            with err ->
                Logging.Debug "Couldn't read the player rating cache: %O" err

    let private save_cache () : unit =
        if cache_dirty then
            cache_dirty <- false

            try
                let lines =
                    ssr_cache
                    |> Seq.map (fun kv ->
                        let values = kv.Value |> Array.map (fun v -> v.ToString(CultureInfo.InvariantCulture))
                        String.Join(" ", Array.append (kv.Key.Split('|')) values))

                File.WriteAllLines(cache_path, lines)
            with err ->
                Logging.Debug "Couldn't save the player rating cache: %O" err

    /// Collects everything the ratings are made of as the scores come in, and reports it as a `State`
    type private Tally() =
        let values = Array.init 8 (fun _ -> ResizeArray<float32>())
        let tops = Array.init 8 (fun _ -> ResizeArray<ScoreRating>())
        let rated_charts = HashSet<string>()
        let mutable scores = 0
        let mutable no_bridge = false

        member this.Charts = rated_charts.Count

        member this.NoBridge
            with get () = no_bridge
            and set v = no_bridge <- v

        member this.Scores = scores

        member this.Add(score: ScoreRating) : unit =
            scores <- scores + 1
            rated_charts.Add score.ChartId |> ignore

            for i in 0 .. 7 do
                values.[i].Add score.Values.[i]
                let list = tops.[i]
                list.Add score

                // keep each list to the scores that could actually appear in a top 50, so a library
                // of thousands of scores doesn't grow eight lists of thousands of entries
                if list.Count > TOP_SCORES * 4 then
                    let kept = list |> Seq.sortByDescending (fun s -> s.Values.[i]) |> Seq.truncate TOP_SCORES |> Seq.toArray
                    list.Clear()
                    list.AddRange kept

        /// An already-tallied score, straight from the cache
        member this.Add(chart_id: string, timestamp: int64, meta: (string * string) option, rate: float32, values: float32 array) : unit =
            let title, difficulty_name =
                match meta with
                | Some(title, difficulty_name) -> title, difficulty_name
                | None -> chart_id, ""

            let score: ScoreRating =
                { ChartId = chart_id
                  Timestamp = timestamp
                  Title = title
                  DifficultyName = difficulty_name
                  Rate = rate
                  Values = values }

            this.Add score

        member this.Report(progress: int, total: int, complete: bool) : State =
            let skillsets = Array.init SKILLSETS.Length (fun i -> aggregate values.[i + 1])

            { Skillsets = skillsets
              Overall = if skillsets.Length = 0 then 0.0f else Array.average skillsets
              Done = progress
              Total = total
              Charts = this.Charts
              Scores = scores
              Complete = complete
              NoBridge = no_bridge
              TopScores =
                Array.init 8 (fun i ->
                    tops.[i]
                    |> Seq.sortByDescending (fun s -> s.Values.[i])
                    |> Seq.truncate TOP_SCORES
                    |> Seq.toArray) }

    let private publish (tally: Tally) (progress: int) (total: int) (complete: bool) : unit =
        let next = tally.Report(progress, total, complete)
        lock state_lock (fun () -> state <- Some next)

    /// Every personal best is one score to rate - the same score can be a best in several rulesets,
    /// and each of the three metrics records it separately, so they're deduplicated by timestamp
    let private bests_of (save_data: ChartSaveData) : int64 array =
        save_data.PersonalBests
        |> Seq.collect (fun kv ->
            let bests = kv.Value

            seq {
                for _, _, timestamp in bests.Accuracy do
                    yield timestamp

                for _, _, timestamp in bests.Grade do
                    yield timestamp

                for _, _, timestamp in bests.Lamp do
                    yield timestamp
            }
        )
        |> Seq.distinct
        |> Seq.toArray

    /// The charts you have scores on, each with the timestamps of the scores to rate. Etterna only
    /// rates dance-single, so other keymodes are left out entirely rather than loaded and skipped
    let private played_charts () : (string * int64 array * (string * string)) array =
        Content.Charts.Entries
        |> Seq.choose (fun meta ->
            match Content.UserData.TryGetCachedChartData meta.Hash with
            | Some save_data when meta.Keys = 4 && save_data.Scores.Length > 0 ->
                let timestamps = bests_of save_data

                if timestamps.Length > 0 then Some(meta.Hash, timestamps, (meta.Title, meta.DifficultyName)) else None
            | _ -> None
        )
        |> Seq.toArray

    let private rate_scores () : unit =
        try
            load_cache ()

            let charts_to_rate = played_charts ()
            let total = charts_to_rate |> Array.sumBy (fun (_, timestamps, _) -> timestamps.Length)
            let tally = Tally()
            let progress = ref 0

            for chart_id, timestamps, (title, difficulty_name) in charts_to_rate do
                let save_data = Content.UserData.GetChartData chart_id
                let chart = ref (None: Chart option)
                let chart_loaded = ref false

                // loading a chart means parsing it, so it's only done for scores that aren't cached
                let chart_for_rating () : Chart option =
                    if not chart_loaded.Value then
                        chart_loaded.Value <- true

                        chart.Value <-
                            match Content.Charts.GetChart chart_id with
                            | Ok loaded -> Some loaded
                            | Error err ->
                                Logging.Debug "Couldn't load chart '%s' for player ratings: %s" chart_id err
                                None

                    chart.Value

                let record (values: float32 array) (rate: Rate) (timestamp: int64) : unit =
                    tally.Add(chart_id, timestamp, Some(title, difficulty_name), rate / 1.0f<rate>, values)

                let rate_score (score: Prelude.Data.UserDatabase.Score) : unit =
                    match chart_for_rating () with
                    | None -> tally.NoBridge <- true
                    | Some chart ->
                        try
                            let with_mods = ModState.apply score.Mods chart
                            let note_data = with_mods.ToNoteData()

                            let scoring =
                                ScoreProcessor.ProcessEntireReplay(
                                    Wife3.create 4,
                                    Replay.FromByteArray score.Replay,
                                    with_mods,
                                    score.Rate
                                )

                            let goal = scoring.Accuracy

                            if not (Double.IsNaN goal || Double.IsInfinity goal) then
                                // the ruleset the score was played on is deliberately ignored:
                                // Etterna rates every score as wife3 judge 4
                                match
                                    MinaCalcRating.calculate_ssr score.Rate note_data (Math.Clamp(goal, 0.0, 1.0))
                                with
                                | Some values when Array.exists (fun (v: float32) -> v > 0.0f) values ->
                                    ssr_cache.[cache_key chart_id score.Timestamp] <- values
                                    cache_dirty <- true
                                    record values score.Rate score.Timestamp
                                | _ -> tally.NoBridge <- true
                        with err ->
                            Logging.Debug "Couldn't rate score %i for player ratings: %O" score.Timestamp err

                for timestamp in timestamps do
                    match save_data.ScoreByTimestamp timestamp with
                    // failed and imported scores have no wife3 replay worth rating
                    | Some score when not score.IsFailed && not score.IsImported && score.Replay.Length > 0 ->
                        match ssr_cache.TryGetValue(cache_key chart_id timestamp) with
                        | true, cached -> record cached score.Rate timestamp
                        | false, _ -> rate_score score
                    | _ -> ()

                    progress.Value <- progress.Value + 1

                    // the ratings are republished as they firm up, so the page fills in as it goes
                    if progress.Value % 4 = 0 || progress.Value = total then
                        publish tally progress.Value total false

            publish tally progress.Value total true
            save_cache ()
            running <- false
        with err ->
            Logging.Error "Couldn't calculate player ratings: %O" err
            lock state_lock (fun () -> state <- None)
            save_cache ()
            running <- false

    /// Starts rating every stored score in the background, unless that's already happening
    let recalculate () : unit =
        if not running then
            running <- true
            let thread = Thread(fun () -> rate_scores ())
            thread.IsBackground <- true
            thread.Name <- "Interlude player ratings"
            thread.Start()

    /// Forgets the current ratings, so the next `recalculate` does the work again
    let invalidate () : unit = lock state_lock (fun () -> state <- None)
