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

    /// Progress carried over from a saved skill chart profile. Those scores were played somewhere
    /// else, so there is no replay here to re-rate - their SSRs are kept exactly as the profile
    /// recorded them and folded into the live ratings. That way switching to Live after merging
    /// keeps the old progress and new plays add to it instead of starting over.
    module Inherited =

        let FOLDER = Path.Combine(get_game_folder "Data", "SkillChart")
        let private PATH = Path.Combine(FOLDER, "inherited.txt")
        let private HEADER = "interlude-inherited 1"
        let private guard = obj ()

        let mutable private entries: ScoreRating array = [||]
        let mutable private sources: string array = [||]
        let mutable private loaded = false

        let private number (text: string) : float32 =
            match Single.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture) with
            | true, value -> value
            | _ -> 0.0f

        /// A merged score has no chart id here, so its identity is its name, rate and timestamp
        /// Timestamps go through float maths elsewhere, which can't hold a 1.7e9 integer exactly -
        /// they're read as whole numbers here so a merged score still matches the real one it came from
        let private whole (text: string) : int64 =
            match Int64.TryParse text with
            | true, value -> value
            | _ -> 0L

        /// A merged score has no chart id here, so its identity is its name, rate and timestamp.
        /// Public so the rating pass can tell a merged score from the same score played for real.
        let identity (title: string) (difficulty_name: string) (rate: float32) (timestamp: int64) : string =
            sprintf "%s|%s|%s|%i" title difficulty_name (rate.ToString(CultureInfo.InvariantCulture)) timestamp

        let private key (score: ScoreRating) : string =
            identity score.Title score.DifficultyName score.Rate score.Timestamp

        let private load () : unit =
            if not loaded then
                loaded <- true

                try
                    if File.Exists PATH then
                        let lines = File.ReadAllLines PATH

                        if lines.Length > 0 && lines.[0] = HEADER then
                            let scores = ResizeArray<ScoreRating>()
                            let from = ResizeArray<string>()

                            for line in lines |> Array.skip 1 do
                                if line.StartsWith "from=" then from.Add(line.Substring 5)
                                elif line.StartsWith "score=" then
                                    let parts = line.Substring 6 |> fun text -> text.Split('\t')

                                    if parts.Length = 5 then
                                        let values = parts.[4].Split(',') |> Array.map number

                                        if values.Length = 8 then
                                            scores.Add
                                                { ChartId = "inherited:" + identity parts.[1] parts.[2] (number parts.[3]) (whole parts.[0])
                                                  Timestamp = whole parts.[0]
                                                  Title = parts.[1]
                                                  DifficultyName = parts.[2]
                                                  Rate = number parts.[3]
                                                  Values = values }

                            entries <- scores.ToArray() |> Array.distinctBy key
                            sources <- from.ToArray()

                            Logging.Debug "Loaded %i merged score ratings" entries.Length
                with err ->
                    Logging.Debug "Couldn't read merged skill chart scores: %O" err

        let private save () : unit =
            try
                Directory.CreateDirectory FOLDER |> ignore
                let clean (text: string) = text.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ')

                let lines =
                    seq {
                        yield HEADER

                        for source in sources do
                            yield "from=" + clean source

                        for score in entries do
                            yield
                                sprintf
                                    "score=%i\t%s\t%s\t%s\t%s"
                                    score.Timestamp
                                    (clean score.Title)
                                    (clean score.DifficultyName)
                                    (score.Rate.ToString(CultureInfo.InvariantCulture))
                                    (score.Values
                                     |> Array.map (fun value -> value.ToString(CultureInfo.InvariantCulture))
                                     |> String.concat ",")
                    }

                File.WriteAllLines(PATH, lines)
            with err ->
                Logging.Error "Couldn't save merged skill chart scores: %O" err

        /// Every merged score, ready to be added to the live ratings
        let all () : ScoreRating array =
            lock guard (fun () ->
                load ()
                entries)

        /// The profiles that were merged in, for showing where the extra progress came from
        let source_names () : string array =
            lock guard (fun () ->
                load ()
                sources)

        let count () : int = (all ()).Length

        /// Folds a profile's scores into the live ratings, skipping any that are already merged in.
        /// Returns how many were added.
        let add (source: string) (scores: ScoreRating seq) : int =
            lock guard (fun () ->
                load ()

                let known = HashSet<string>(entries |> Array.map key)

                let fresh =
                    scores
                    |> Seq.filter (fun score -> known.Add(key score))
                    |> Seq.toArray

                if fresh.Length > 0 then
                    entries <- Array.append entries fresh

                    if not (Array.contains source sources) then
                        sources <- Array.append sources [| source |]

                    save ()

                fresh.Length)

        /// Forgets every merged score - the live ratings go back to being only your own plays
        let clear () : unit =
            lock guard (fun () ->
                load ()
                entries <- [||]
                sources <- [||]
                save ())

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
            // so a merged score that is also one of your own plays isn't counted twice
            let real_keys = HashSet<string>()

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
                    real_keys.Add(Inherited.identity title difficulty_name (rate / 1.0f<rate>) timestamp) |> ignore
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

            // progress merged in from a saved profile counts towards the live ratings too
            for score in Inherited.all () do
                if not (real_keys.Contains(Inherited.identity score.Title score.DifficultyName score.Rate score.Timestamp)) then
                    tally.Add score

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

    /// Ratings again after something changed underneath them - waits for a run that is already going,
    /// so a merge made mid-run isn't lost. The old numbers stay on screen until the new ones arrive.
    let refresh () : unit =
        let thread =
            Thread(fun () ->
                while running do
                    Thread.Sleep 100

                recalculate ())

        thread.IsBackground <- true
        thread.Name <- "Interlude player ratings refresh"
        thread.Start()

    /// Forgets the current ratings, so the next `recalculate` does the work again
    let invalidate () : unit = lock state_lock (fun () -> state <- None)
