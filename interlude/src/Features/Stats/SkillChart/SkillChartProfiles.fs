namespace Interlude.Features.Stats

open System
open System.Globalization
open System.IO
open Percyqaz.Common
open Prelude
open Interlude.UI

/// Saved skill charts. Each profile is a snapshot of the ratings and the scores behind them, kept as
/// a file in `Data/SkillChart/Profiles` so you can keep more than one - "before I started practising
/// stamina", "1.0x only", whatever you want to compare against later.
///
/// The live ratings are not a profile: they come from your scores as they are now. Selecting a saved
/// profile shows that snapshot instead, without touching the live numbers.
module SkillChartProfiles =

    let FOLDER = Path.Combine(get_game_folder "Data", "SkillChart", "Profiles")

    let private HEADER = "interlude-skillchart 1"

    type Profile =
        {
            Name: string
            SavedAt: int64
            State: PlayerRating.State
        }

    let private path_of (name: string) : string = Path.Combine(FOLDER, name + ".profile")

    /// Names come from the user, so anything that isn't safe in a file name becomes an underscore
    let sanitise (name: string) : string =
        let cleaned =
            name.Trim()
            |> Seq.map (fun c ->
                if Char.IsLetterOrDigit c || c = ' ' || c = '-' || c = '_' || c = '\'' then c else '_')
            |> Array.ofSeq
            |> String

        if cleaned = "" then "Profile" else cleaned

    /// A timestamp is a 1.7e9 integer, which float maths can't hold exactly - read it whole so a
    /// profile's scores can be matched against the ones in the database later
    let private whole (text: string) : int64 =
        match Int64.TryParse text with
        | true, value -> value
        | _ -> 0L

    let private number (text: string) : float32 =
        match Single.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture) with
        | true, value -> value
        | _ -> 0.0f

    let private numbers (text: string) : float32 array =
        text.Split(',') |> Array.map number

    let list () : Profile array =
        try
            Directory.CreateDirectory FOLDER |> ignore

            Directory.GetFiles(FOLDER, "*.profile")
            |> Array.choose (fun file ->
                try
                    let lines = File.ReadAllLines file
                    if lines.Length = 0 || lines.[0] <> HEADER then None
                    else
                        let fields =
                            lines
                            |> Array.skip 1
                            |> Array.choose (fun line ->
                                let separator = line.IndexOf('=')
                                if separator > 0 then Some(line.Substring(0, separator), line.Substring(separator + 1))
                                else None)
                            |> dict

                        let scores =
                            lines
                            |> Array.skip 1
                            |> Array.filter (fun line -> line.StartsWith "score=")
                            |> Array.choose (fun line ->
                                let parts = line.Substring(6).Split('\t')

                                if parts.Length = 12 then
                                    let score: PlayerRating.ScoreRating =
                                        { ChartId = ""
                                          Timestamp = whole parts.[0]
                                          Title = parts.[1]
                                          DifficultyName = parts.[2]
                                          Rate = number parts.[3]
                                          Values = Array.init 8 (fun i -> number parts.[i + 4]) }

                                    Some score
                                else
                                    None)

                        let skillsets =
                            if fields.ContainsKey "skillsets" then numbers fields.["skillsets"]
                            else Array.zeroCreate<float32> PlayerRating.SKILLSETS.Length

                        let overall =
                            if fields.ContainsKey "overall" then number fields.["overall"]
                            else Array.average skillsets

                        // the profile stores its own top scores, split back out by which column of
                        // SSRs each one is ranked by
                        let tops =
                            Array.init 8 (fun i ->
                                scores
                                |> Array.sortByDescending (fun s -> s.Values.[i])
                                |> Array.truncate PlayerRating.TOP_SCORES)

                        Some
                            { Name =
                                if fields.ContainsKey "name" then fields.["name"]
                                else Path.GetFileNameWithoutExtension file
                              SavedAt = if fields.ContainsKey "saved" then int64 (number fields.["saved"]) else 0L
                              State =
                                { PlayerRating.State.Skillsets = skillsets
                                  Overall = overall
                                  Done = if fields.ContainsKey "scores" then int (number fields.["scores"]) else 0
                                  Total = if fields.ContainsKey "scores" then int (number fields.["scores"]) else 0
                                  Charts = if fields.ContainsKey "charts" then int (number fields.["charts"]) else 0
                                  Scores = if fields.ContainsKey "scores" then int (number fields.["scores"]) else 0
                                  Complete = true
                                  NoBridge = false
                                  TopScores = tops } }
                with err ->
                    Logging.Debug "Couldn't read skill chart profile '%s': %O" file err
                    None
            )
            |> Array.sortBy (fun profile -> profile.Name)
        with err ->
            Logging.Debug "Couldn't list skill chart profiles: %O" err
            [||]

    let save (name: string) (state: PlayerRating.State) : Profile option =
        try
            Directory.CreateDirectory FOLDER |> ignore
            let name = sanitise name
            let saved_at = DateTimeOffset.UtcNow.ToUnixTimeSeconds()

            let lines =
                seq {
                    yield HEADER
                    yield sprintf "name=%s" name
                    yield sprintf "saved=%i" saved_at
                    yield sprintf "overall=%s" (state.Overall.ToString(CultureInfo.InvariantCulture))

                    yield
                        sprintf
                            "skillsets=%s"
                            (state.Skillsets
                             |> Array.map (fun v -> v.ToString(CultureInfo.InvariantCulture))
                             |> String.concat ",")

                    yield sprintf "charts=%i" state.Charts
                    yield sprintf "scores=%i" state.Scores

                    // every score that appears in any of the eight top 50s, once
                    let unique =
                        state.TopScores
                        |> Array.collect id
                        |> Array.distinctBy (fun score -> score.ChartId, score.Timestamp)
                        |> Array.sortByDescending (fun score -> score.Values.[0])
                        |> Array.truncate (PlayerRating.TOP_SCORES * 8)

                    for score in unique do
                        let clean (text: string) = text.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ')

                        yield
                            sprintf
                                "score=%i\t%s\t%s\t%s\t%s"
                                score.Timestamp
                                (clean score.Title)
                                (clean score.DifficultyName)
                                (score.Rate.ToString(CultureInfo.InvariantCulture))
                                (score.Values
                                 |> Array.map (fun v -> v.ToString(CultureInfo.InvariantCulture))
                                 |> String.concat "\t")
                }

            File.WriteAllLines(path_of name, lines)
            Some { Name = name; SavedAt = saved_at; State = state }
        with err ->
            Logging.Error "Couldn't save skill chart profile '%s': %O" name err
            None

    let delete (name: string) : unit =
        try
            File.Delete(path_of name)
        with err ->
            Logging.Debug "Couldn't delete skill chart profile '%s': %O" name err

/// What the Skill chart page is currently showing: your live ratings, or a saved profile
module SkillChartView =

    let LIVE = ""

    let selected: Setting<string> = Setting.simple LIVE

    let mutable private profiles: SkillChartProfiles.Profile array = [||]

    let refresh () : unit = profiles <- SkillChartProfiles.list ()

    let list () : SkillChartProfiles.Profile array = profiles

    let is_live () : bool = selected.Value = LIVE

    let current () : PlayerRating.State option =
        if is_live () then PlayerRating.current ()
        else
            profiles
            |> Array.tryFind (fun profile -> profile.Name = selected.Value)
            |> Option.map (fun profile -> profile.State)

    let current_name () : string =
        if is_live () then %"stats.skillchart.profiles.live" else selected.Value

    /// Takes a snapshot of the live ratings under a new name, and switches to it
    let save_current (name: string) : unit =
        match PlayerRating.current () with
        | Some state ->
            match SkillChartProfiles.save name state with
            | Some profile ->
                refresh ()
                selected.Value <- profile.Name
            | None -> ()
        | None -> ()

    let merged_count () : int = PlayerRating.Inherited.count ()

    let merged_sources () : string array = PlayerRating.Inherited.source_names ()

    /// Folds the selected profile's scores into the live ratings, then switches to Live - so the
    /// progress you brought over keeps building instead of sitting frozen in a snapshot
    let merge_current () : unit =
        if not (is_live ()) then
            match profiles |> Array.tryFind (fun profile -> profile.Name = selected.Value) with
            | Some profile ->
                let scores =
                    profile.State.TopScores
                    |> Array.collect id
                    |> Array.distinctBy (fun score -> score.Timestamp, score.Title, score.DifficultyName)
                    // a score with no SSRs at all would only inflate the score count
                    |> Array.filter (fun score -> Array.exists (fun value -> value > 0.0f) score.Values)

                PlayerRating.Inherited.add profile.Name scores |> ignore
                selected.Value <- LIVE
                PlayerRating.refresh ()
            | None -> ()

    /// Takes merged progress back out, leaving only your own plays
    let clear_merged () : unit =
        PlayerRating.Inherited.clear ()
        PlayerRating.refresh ()

    let delete_current () : unit =
        if not (is_live ()) then
            SkillChartProfiles.delete selected.Value
            refresh ()
            selected.Value <- LIVE
