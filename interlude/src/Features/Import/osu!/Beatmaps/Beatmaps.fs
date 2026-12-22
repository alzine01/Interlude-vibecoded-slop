namespace Interlude.Features.Import.Osu

open System
open System.Globalization
open Percyqaz.Common
open Percyqaz.Flux.Windowing
open Percyqaz.Flux.UI
open Prelude
open Prelude.Data
open Interlude.UI

type BeatmapStatusToggle =
    static member Create(label: string, status: int, color: Color, statuses: Setting<Set<int>>) : AngledButton =
        let active () = statuses.Value.Contains status

        let button =
            AngledButton(
                (fun () -> if active () then Icons.CHECK + " " + label else Icons.X + " " + label),
                (fun () ->
                    if active () then
                        Setting.app (Set.remove status) statuses
                    else
                        Setting.app (Set.add status) statuses
                ),
                // surfaces follow the palette so they respect light/dark mode
                (fun () -> !*(if active () then Palette.MAIN.O2 else Palette.DARK.O1))
            )

        button.TextColor <- fun () -> (if active () then color else Colors.grey_2), Colors.shadow_1
        button

/// Everything the search can be narrowed down to that the mirrors can't do for us.
/// These live here rather than on a page so the filter page and the search page always agree, and they
/// are kept for as long as the game runs, like the osu! website remembers a filter you set.
module BeatmapFilters =

    let private ANY = "any"

    /// Set by whichever search page is on screen, so a filter change can redraw the results
    let mutable private on_change: unit -> unit = ignore

    let attach (callback: unit -> unit) = on_change <- callback
    let detach () = on_change <- ignore

    let private setting (initial: string) : Setting<string> =
        Setting.simple initial |> Setting.trigger(fun _ -> on_change ())

    let keys = setting ANY
    let stars = setting ANY
    let bpm = setting ANY
    let length = setting ANY
    let genre = setting ANY
    let language = setting ANY
    let artist = setting ""

    /// Set when the dropdown above is on `custom`, so a range like `5.5-7.2` can be typed by hand
    let CUSTOM = "custom"
    let stars_custom = setting "5-7"
    let bpm_custom = setting "150-200"
    /// In minutes, because nobody knows how many seconds long a 4 minute map is
    let length_custom = setting "1.5-4"

    let keys_options: (string * string) array =
        [|
            ANY, %"beatmap_browser.filter.any"
            "4", "4K"
            "5", "5K"
            "6", "6K"
            "7", "7K"
            "8", "8K+"
        |]

    let stars_options: (string * string) array =
        [|
            ANY, %"beatmap_browser.filter.any"
            "0-3", "0 - 2.9"
            "3-4", "3 - 3.9"
            "4-5", "4 - 4.9"
            "5-6", "5 - 5.9"
            "6-7", "6 - 6.9"
            "7", "7+"
            CUSTOM, %"beatmap_browser.filter.custom"
        |]

    let bpm_options: (string * string) array =
        [|
            ANY, %"beatmap_browser.filter.any"
            "0-120", "< 120"
            "120-160", "120 - 160"
            "160-200", "160 - 200"
            "200", "200+"
            CUSTOM, %"beatmap_browser.filter.custom"
        |]

    let length_options: (string * string) array =
        [|
            ANY, %"beatmap_browser.filter.any"
            "0-60", "< 1 min"
            "60-120", "1 - 2 min"
            "120-240", "2 - 4 min"
            "240-360", "4 - 6 min"
            "360", "6 min +"
            CUSTOM, %"beatmap_browser.filter.custom"
        |]

    let genre_options: (string * string) array =
        [|
            ANY, %"beatmap_browser.filter.any"
            "Video Game", "Video Game"
            "Anime", "Anime"
            "Pop", "Pop"
            "Novelty", "Novelty"
            "Hip Hop", "Hip Hop"
            "Electronic", "Electronic"
            "Metal", "Metal"
            "Classical", "Classical"
            "Folk", "Folk"
            "Jazz", "Jazz"
            "Other", "Other"
            "Unspecified", "Unspecified"
        |]

    let language_options: (string * string) array =
        [|
            ANY, %"beatmap_browser.filter.any"
            "English", "English"
            "Japanese", "Japanese"
            "Chinese", "Chinese"
            "Instrumental", "Instrumental"
            "Korean", "Korean"
            "French", "French"
            "German", "German"
            "Swedish", "Swedish"
            "Spanish", "Spanish"
            "Italian", "Italian"
            "Russian", "Russian"
            "Polish", "Polish"
            "Other", "Other"
            "Unspecified", "Unspecified"
        |]

    /// Only the mania difficulties this browser shows at all
    let mania (set: MinoBeatmapSet) : MinoBeatmap array =
        set.beatmaps |> Array.filter(fun bm -> bm.mode = "mania" && bm.cs >= 3.0 && bm.cs <= 10.0)

    let rating (set: MinoBeatmapSet) : float =
        MinoField.number set.rating |> Option.defaultValue 0.0

    let private hardest (beatmaps: MinoBeatmap array) : float =
        beatmaps |> Array.fold(fun best bm -> max best bm.difficulty_rating) 0.0

    /// The star rating of the set's hardest mania difficulty
    let difficulty (set: MinoBeatmapSet) : float = hardest (mania set)

    let private longest (beatmaps: MinoBeatmap array) : float =
        beatmaps |> Array.fold(fun best bm -> max best (MinoField.length bm |> Option.defaultValue 0.0)) 0.0

    /// The set's own bpm, or the average of its difficulties if the mirror only puts it there
    let private tempo (set: MinoBeatmapSet) (beatmaps: MinoBeatmap array) : float =
        match set.bpm with
        | Some bpm when bpm > 0.0 -> bpm
        | _ ->
            let bpms = beatmaps |> Array.choose(fun bm -> bm.bpm) |> Array.filter(fun bpm -> bpm > 0.0)

            if bpms.Length = 0 then 0.0
            else Array.average bpms

    let private number_of (text: string) : float option =
        match Double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture) with
        | true, parsed -> Some parsed
        | _ -> None

    /// Reads a range like "120-160" or "200" - the first number is the lower bound, the second the
    /// exclusive upper one, and a single number means "this or more". Anything unparseable is ignored
    /// rather than throwing, because this runs against a field the user is still typing into.
    let private in_range (value: float) (range: string) : bool =
        if range = ANY || range.Trim() = "" then
            true
        else
            match range.Trim().Split '-' with
            | [| only |] -> number_of only |> Option.map (fun low -> value >= low) |> Option.defaultValue true
            | [| low; high |] ->
                match number_of low, number_of high with
                | Some low, Some high -> value >= low && value < high
                | _ -> true
            | _ -> true

    /// Turns a hand-typed range into one `in_range` understands, in the unit the filter compares in
    let private scaled_range (raw: string) (scale: float) : string =
        match raw.Trim().Split '-' with
        | [| only |] ->
            number_of only
            |> Option.map (fun value -> sprintf "%.6f" (value * scale))
            |> Option.defaultValue ANY
        | [| low; high |] ->
            match number_of low, number_of high with
            | Some low, Some high -> sprintf "%.6f-%.6f" (low * scale) (high * scale)
            | _ -> ANY
        | _ -> ANY

    /// osu!'s genre and language ids, which the API takes as `g` and `l`
    let private genre_ids: (string * int) list =
        [
            "Unspecified", 1
            "Video Game", 2
            "Anime", 3
            "Rock", 4
            "Pop", 5
            "Other", 6
            "Novelty", 7
            "Hip Hop", 8
            "Electronic", 9
            "Metal", 10
            "Classical", 11
            "Folk", 12
            "Jazz", 13
        ]

    let private language_ids: (string * int) list =
        [
            "Unspecified", 0
            "Other", 1
            "English", 2
            "Japanese", 3
            "Chinese", 4
            "Instrumental", 5
            "Korean", 6
            "French", 7
            "German", 8
            "Swedish", 9
            "Spanish", 10
            "Italian", 11
            "Russian", 12
            "Polish", 13
        ]

    let private id_of (wanted: string) (table: (string * int) list) : int option =
        table |> List.tryFind(fun (name, _) -> name = wanted) |> Option.map snd

    let genre_id () : int option = id_of genre.Value genre_ids
    let language_id () : int option = id_of language.Value language_ids

    let stars_range () = if stars.Value = CUSTOM then scaled_range stars_custom.Value 1.0 else stars.Value
    let bpm_range () = if bpm.Value = CUSTOM then scaled_range bpm_custom.Value 1.0 else bpm.Value

    /// Typed by hand in minutes, compared in seconds
    let length_range () =
        if length.Value = CUSTOM then scaled_range length_custom.Value 60.0 else length.Value

    /// Matches a genre/language filter against whichever of osu!'s two shapes the mirror sent. When
    /// neither is there the set is kept, because the search itself was already narrowed.
    let private contains (wanted: string) (table: (string * int) list) (id: int option) (actual: string option) : bool =
        if wanted = ANY then
            true
        else
            match actual with
            | Some name -> String.Equals(name, wanted, StringComparison.OrdinalIgnoreCase)
            | None ->
                match id, id_of wanted table with
                | Some actual_id, Some wanted_id -> actual_id = wanted_id
                | _ -> true

    let matches (set: MinoBeatmapSet) : bool =
        let beatmaps = mania set

        if beatmaps.Length = 0 then
            false
        else
            let keys_match =
                match keys.Value with
                | "8" -> beatmaps |> Array.exists(fun bm -> bm.cs >= 8.0)
                | id ->
                    match Int32.TryParse id with
                    | true, wanted -> beatmaps |> Array.exists(fun bm -> int bm.cs = wanted)
                    | _ -> true

            let artist_match =
                artist.Value.Trim() = ""
                || set.artist.IndexOf(artist.Value.Trim(), StringComparison.OrdinalIgnoreCase) >= 0

            keys_match
            && artist_match
            && in_range (hardest beatmaps) (stars_range ())
            && in_range (tempo set beatmaps) (bpm_range ())
            && in_range (longest beatmaps) (length_range ())
            && contains genre.Value genre_ids (MinoField.identifier set.genre_id) (MinoField.named set.genre)
            && contains language.Value language_ids (MinoField.identifier set.language_id) (MinoField.named set.language)

    /// The part of osu!'s search syntax that names a specific artist or keymode - narrowing the search
    /// itself is the only way to get every 7K map rather than the 7K maps that happen to be on page 1
    let hint_query () : string =
        let parts = ResizeArray<string>()

        if artist.Value.Trim() <> "" then
            let value = artist.Value.Trim()

            // quoting is osu!'s syntax for a value with spaces in it, and a mirror that doesn't strip
            // quotes will still find a single word without them
            parts.Add(if value.Contains " " then sprintf "artist=\"%s\"" value else sprintf "artist=%s" value)

        match keys.Value with
        | "8" -> ()
        | id ->
            match Int32.TryParse id with
            | true, wanted -> parts.Add(sprintf "keys=%i" wanted)
            | _ -> ()

        String.concat " " parts

    /// Everything a search depends on, so a change can be told apart from a redraw
    let signature () : string =
        String.concat
            "|"
            [
                hint_query ()
                stars_range ()
                bpm_range ()
                length_range ()
                genre.Value
                language.Value
            ]

    /// How many filters are set, for the badge on the Filters button
    let active_count () : int =
        [
            keys.Value
            stars.Value
            bpm.Value
            length.Value
            genre.Value
            language.Value
        ]
        |> List.filter(fun value -> value <> ANY)
        |> List.length
        |> fun count -> if artist.Value.Trim() <> "" then count + 1 else count

    let reset () : unit =
        artist.Set ""
        keys.Set ANY
        stars.Set ANY
        bpm.Set ANY
        length.Set ANY
        genre.Set ANY
        language.Set ANY

[<RequireQualifiedAccess>]
type private BeatmapSearchKind =
    /// catboy, which only matches whole words - searching "hurricani" finds nothing
    | Exact
    /// osu.direct, which matches partial words and ranks by relevance
    | Fuzzy

type private BeatmapSearch =
    {
        Url: string
        Query: string
        Page: int
        /// Which ordering this page came from, so a scan that runs out of one can move on
        Order: string
        Kind: BeatmapSearchKind
        /// Whether the query carried osu! search hints (`artist=`, `keys=`), which a mirror that
        /// doesn't understand them will answer with nothing
        Hints: bool
        /// Fetches the next page, from the same mirror
        NextPage: unit -> unit
    }

/// The filters the mirrors can't apply for us, so they're applied to whatever has been loaded
type BeatmapFilterPage() =
    inherit Page()

    override this.Content() : Widget =
        page_container()
            .With(
                    PageTextEntry(%"beatmap_browser.filter.artist", BeatmapFilters.artist).Pos(0),
                    PageSetting(
                        %"beatmap_browser.filter.keys",
                        SelectDropdown(BeatmapFilters.keys_options, BeatmapFilters.keys)
                    )
                        .Pos(3),
                    PageSetting(
                        %"beatmap_browser.filter.stars",
                        SelectDropdown(BeatmapFilters.stars_options, BeatmapFilters.stars)
                    )
                        .Pos(5),
                    PageTextEntry(%"beatmap_browser.filter.stars_custom", BeatmapFilters.stars_custom)
                        .Pos(7)
                        .Conditional(fun () -> BeatmapFilters.stars.Value = BeatmapFilters.CUSTOM),
                    PageSetting(%"beatmap_browser.filter.bpm", SelectDropdown(BeatmapFilters.bpm_options, BeatmapFilters.bpm))
                        .Pos(9),
                    PageTextEntry(%"beatmap_browser.filter.bpm_custom", BeatmapFilters.bpm_custom)
                        .Pos(11)
                        .Conditional(fun () -> BeatmapFilters.bpm.Value = BeatmapFilters.CUSTOM),
                    PageSetting(
                        %"beatmap_browser.filter.length",
                        SelectDropdown(BeatmapFilters.length_options, BeatmapFilters.length)
                    )
                        .Pos(13),
                    PageTextEntry(%"beatmap_browser.filter.length_custom", BeatmapFilters.length_custom)
                        .Pos(15)
                        .Conditional(fun () -> BeatmapFilters.length.Value = BeatmapFilters.CUSTOM),
                    PageSetting(
                        %"beatmap_browser.filter.genre",
                        SelectDropdown(BeatmapFilters.genre_options, BeatmapFilters.genre)
                    )
                        .Pos(17),
                    PageSetting(
                        %"beatmap_browser.filter.language",
                        SelectDropdown(BeatmapFilters.language_options, BeatmapFilters.language)
                    )
                        .Pos(19),
                    PageButton(%"beatmap_browser.filter.reset", fun () -> BeatmapFilters.reset ()).Pos(21)
                )

    override this.Title = %"beatmap_browser.filters"

type BeatmapBrowserPage() =
    inherit Page()

    let WIDTH = 1400.0f
    let MARGIN_TOP = 20.0f

    let thumbnails = BeatmapThumbnails()

    // two cards per row, like the osu! website's beatmap listing
    let items = GridFlowContainer<BeatmapImportCard>(BeatmapImportCard.HEIGHT, 2)
    do items.Spacing <- (Style.PADDING * 3.0f, Style.PADDING * 3.0f)

    let scroll_container = ScrollContainer(items, Margin = Style.PADDING)

    let mutable result_count = 0

    let search_text = Setting.simple ""
    let query_order = Setting.simple "date"
    let descending_order = Setting.simple true
    let statuses = Setting.simple(Set.singleton 1)

    /// Every set the mirrors have handed us, filtered and ordered as the user asks for on screen
    let loaded = ResizeArray<MinoBeatmapSet>()

    let mutable when_at_bottom: (unit -> unit) option = None
    let mutable loading = false

    let status_string () =
        (if statuses.Value.Contains(0) then "status=-2&status=-1&" else "")
        + (statuses.Value |> Seq.map(sprintf "status=%i") |> String.concat "&")

    /// How many sets one request asks for. The mirror happily serves 300+, and every page is a round
    /// trip, so this is the main thing standing between a filtered search and the map it wants
    let PAGE_SIZE = 300

    /// The mirrors' own names for the orderings they can do. Community rating is not one of them, so it
    /// is sorted here instead - over the results that have been loaded so far.
    let server_order (order: string) : string =
        match order with
        | "plays" -> "play_count"
        | "favourites" -> "favourite_count"
        // the list is ordered on this side now, so this only has to be a field the mirror understands
        | "difficulty" -> "difficulty"
        | "title" -> "title"
        | "artist" -> "artist"
        | _ -> "submitted_date"

    /// osu!'s own `g` and `l` parameters, which narrow a search by genre and language
    let category_string () : string =
        (match BeatmapFilters.genre_id () with
         | Some id -> sprintf "&g=%i" id
         | None -> "")
        + (match BeatmapFilters.language_id () with
           | Some id -> sprintf "&l=%i" id
           | None -> "")

    let search_url (use_hints: bool) (kind: BeatmapSearchKind) (query: string) (page: int) (order: string) : string =
        let query =
            if use_hints then
                (query + " " + BeatmapFilters.hint_query ()).Trim()
            else
                query

        match kind with
        | BeatmapSearchKind.Exact ->
            sprintf
                // the mirror takes any page size up to at least 101, and every page is a round trip,
                // so asking for twice as much halves the wait for the same amount of ground covered
                "https://catboy.best/api/v2/search?query=%s&mode=3&sort=%s:%s&limit=%i&offset=%i&%s%s"
                (Uri.EscapeDataString(query))
                order
                (if descending_order.Value then "desc" else "asc")
                PAGE_SIZE
                (page * PAGE_SIZE)
                (status_string())
                (category_string ())
        | BeatmapSearchKind.Fuzzy ->
            // no sort by default, because the mirror's relevance order is exactly what you want
            // when it's picking up a word you haven't finished typing
            sprintf
                "https://osu.direct/api/v2/search?query=%s&mode=3&limit=50&offset=%i&%s%s"
                (Uri.EscapeDataString(query))
                (page * 50)
                (status_string())
                (category_string ())

    /// The ids on screen last time, so a page that adds nothing new doesn't rebuild the whole grid
    let mutable last_shown: int array = [||]

    /// Redraws the grid from the sets that have been loaded, applying the filters and the ordering
    let rebuild () : unit =
        // the pages now arrive in several orderings, so the order on screen is applied here instead
        let ordered (sets: seq<MinoBeatmapSet>) : seq<MinoBeatmapSet> =
            let ascending =
                match query_order.Value with
                | "plays" -> sets |> Seq.sortBy(fun set -> set.play_count)
                | "favourites" -> sets |> Seq.sortBy(fun set -> set.favourite_count)
                | "date" -> sets |> Seq.sortBy(fun set -> set.submitted_date |> Option.defaultValue "")
                | "title" -> sets |> Seq.sortBy(fun set -> set.title.ToLowerInvariant())
                | "artist" -> sets |> Seq.sortBy(fun set -> set.artist.ToLowerInvariant())
                | "difficulty" -> sets |> Seq.sortBy BeatmapFilters.difficulty
                | _ -> sets |> Seq.sortBy BeatmapFilters.rating

            if descending_order.Value then Seq.rev ascending else ascending

        let visible =
            loaded
            // a set can arrive twice when new maps are ranked mid-search and the offsets shift
            |> Seq.distinctBy(fun set -> set.id)
            |> Seq.filter BeatmapFilters.matches
            |> ordered
            |> Array.ofSeq

        result_count <- visible.Length
        let shown = visible |> Array.map(fun set -> set.id)

        // a filtered search reads dozens of pages, and most of them add nothing that matches - so
        // only touch the cards when the list on screen would actually change
        if shown <> last_shown then
            last_shown <- shown
            items.Clear()

            for mapset in visible do
                items.Add(BeatmapImportCard(mapset, (fun () -> BeatmapDetailsPage(mapset).Show()), thumbnails.GetCard))

    /// A query the exact mirror couldn't complete, waiting to be asked of the fuzzy one
    let mutable unanswered_query: string option = None

    /// A page to ask for next, when the one that arrived had nothing matching - done in Update so the
    /// download queue's handler never re-enters the search itself
    let mutable continue_from: BeatmapSearch option = None

    /// A search to repeat without its `keys=` hint, for a mirror that doesn't understand it
    let mutable keys_retry: BeatmapSearch option = None

    /// A page to ask for again, after the mirror failed to answer it
    let mutable retry_page: BeatmapSearch option = None
    let mutable retries = 0

    /// How many pages this scan may read before it waits for the user, and the request it stopped on
    let mutable page_cap = 8
    /// How many matches the scan is looking for before it stops reading
    let mutable match_target = 60
    let mutable rate_limited = false
    /// True when the mirror has handed back an empty page, so there is nothing further to load
    let mutable scan_exhausted = false
    /// The orderings whose pages ran out during this scan, and how many it samples in all
    let mutable dead_orders: string list = []
    let mutable scan_order_count = 1
    /// Consecutive pages that turned up nothing new, and the match count they left behind
    let mutable barren_pages = 0
    let mutable last_matching = 0
    let mutable last_request: BeatmapSearch option = None

    /// Milliseconds since the page opened, and when a filter change should be turned into a search
    let mutable clock = 0.0
    let mutable rescan_at = 0.0

    /// The filters the scan that's loaded was started with
    let mutable last_signature = ""

    /// How many pages of results the current search has pulled in, and the hint it was asked with
    let mutable pages_loaded = 0
    let mutable last_hints = ""

    let json_downloader =
        { new Async.CancelQueue<BeatmapSearch list, (MinoBeatmapSearch option * BeatmapSearch) list>() with
            override this.Process(requests: BeatmapSearch list) =
                async {
                    // the pages of one batch don't depend on each other, so they're fetched at the
                    // same time - a filter that needs eight pages then costs two round trips, not eight
                    let! results =
                        WebServices.download_json_parallel_async<MinoBeatmapSearch>(
                            requests |> List.map (fun request -> request.Url)
                        )

                    let mutable hit_rate_limit = false

                    let parsed =
                        results
                        |> Array.map (function
                            | WebResult.Ok(data: MinoBeatmapSearch) -> Some data
                            | WebResult.HttpError 429 ->
                                // the mirror wants us to slow down - stop the scan instead of retrying
                                Logging.Error "Mino rate limit hit"
                                hit_rate_limit <- true
                                None
                            | WebResult.HttpError code ->
                                Logging.Error "Mino API returned code %i" code
                                None
                            | WebResult.Exception err ->
                                Logging.Error "Error getting Mino data: %O" err
                                None)
                        |> Array.toList

                    if hit_rate_limit then
                        rate_limited <- true
                        Threading.Thread.Sleep(2000)

                    return List.zip parsed requests
                }

            override this.Handle((results: (MinoBeatmapSearch option * BeatmapSearch) list)) =
                let mutable last: BeatmapSearch option = None

                for (data, request) in results do
                    last <- Some request

                    match data with
                    | Some search_results when search_results.Length > 0 ->
                        for mapset in search_results do
                            if BeatmapFilters.mania mapset |> Array.isEmpty |> not then
                                loaded.Add mapset

                        pages_loaded <- pages_loaded + 1
                    // an empty page: the end of that ordering, or a rejected set of hints
                    | Some _ ->
                        if request.Page = 0 && request.Hints then
                            keys_retry <- Some request
                        elif request.Kind = BeatmapSearchKind.Exact && request.Page = 0 && request.Query.Trim() <> "" then
                            unanswered_query <- Some request.Query
                        else
                            // one ordering running out is not the end of the scan - it samples several,
                            // so carry on with the rest before calling the list finished
                            dead_orders <- request.Order :: dead_orders
                    | None ->
                        if request.Page = 0 && request.Hints then
                            // that mirror doesn't understand the search hints, so ask again without them
                            keys_retry <- Some request
                        // catboy needs every word in full, so a half-typed word finds nothing there -
                        // rather than show 'no results', ask the fuzzy mirror once before giving up
                        elif request.Kind = BeatmapSearchKind.Exact && request.Page = 0 && request.Query.Trim() <> "" then
                            unanswered_query <- Some request.Query
                        elif retries < 2 then
                            // a page can just fail on a busy mirror - without this the scan quietly
                            // stops partway and the list looks far shorter than it should be
                            retries <- retries + 1
                            retry_page <- Some request
                        else
                            ()

                rebuild ()

                let matching = loaded |> Seq.filter BeatmapFilters.matches |> Seq.length

                // a page that adds nothing at all is the signal that the filters are rare and the
                // rest of the cap is likely to be just as empty - three in a row is enough
                barren_pages <- if matching > last_matching then 0 else barren_pages + 1
                last_matching <- matching

                if keys_retry.IsSome || unanswered_query.IsSome || retry_page.IsSome then
                    loading <- false
                elif rate_limited then
                    // a rate limit ends the scan quietly; the next search will try again
                    rate_limited <- false
                    loading <- false
                else
                    match last with
                    | None -> loading <- false
                    | Some request ->
                        // A filtered search is carried out here, not by the mirror - neither catboy
                        // nor osu.direct applies genre, language, length, bpm or even the `keys=`
                        // token. So it reads page after page until it has a list worth scrolling.
                        let orders_dead = List.length dead_orders >= scan_order_count

                        if
                            BeatmapFilters.active_count () > 0
                            && matching < match_target
                            && pages_loaded < page_cap
                            && barren_pages < 3
                            && not orders_dead
                        then
                            continue_from <- Some request
                        else
                            if orders_dead then
                                scan_exhausted <- true

                            when_at_bottom <- Some request.NextPage
                            loading <- false
        }

    /// The orderings a scan rotates through. Walking a single ordering means every page is another
    /// slice of the same 50-or-so sets ranked that week - sampling several of them finds matches in a
    /// fraction of the pages, because the mirror can't apply the filters itself.
    let scan_orders () : string array =
        if BeatmapFilters.active_count () > 0 then
            [| server_order query_order.Value; "play_count"; "favourite_count"; "difficulty" |]
            |> Array.distinct
        else
            [| server_order query_order.Value |]

    /// How many pages one batch asks for. The mirror answers them at the same time, so a scan that
    /// needs eight pages of results costs two round trips instead of eight.
    let PARALLEL_PAGES = 4

    let rec search_with (kind: BeatmapSearchKind) (query: string) (step: int) (use_hints: bool) : unit =
        loading <- true
        when_at_bottom <- None

        // each step is the next page of the next ordering, round robin; the ones that ran out are
        // stepped over, which keeps every other ordering's page numbers where they belong
        let orders = scan_orders ()
        scan_order_count <- orders.Length

        // a batch is asked for all at once, so it can't read past the cap - and the fuzzy mirror
        // ignores the ordering, which would make a batch of four the same page four times over
        let room = max 0 (page_cap - pages_loaded)
        let limit = if kind = BeatmapSearchKind.Fuzzy then min 1 room else min PARALLEL_PAGES room

        let batch = ResizeArray<BeatmapSearch>()
        let mutable step = step
        let mutable guard = 0

        while batch.Count < limit && guard < 512 do
            guard <- guard + 1

            let order = orders.[step % orders.Length]

            if List.contains order dead_orders then
                // nothing further to ask of that one
                step <- step + 1
            else
                let page = step / orders.Length

                batch.Add
                    { Url = search_url use_hints kind query page order
                      Query = query
                      Page = step
                      Order = order
                      Kind = kind
                      Hints = use_hints
                      NextPage = (fun () -> search_with kind query (step + 1) use_hints) }

                step <- step + 1

        match List.ofSeq batch with
        | [] when room <= 0 ->
            // the cap is what stopped it, not the mirror running out
            loading <- false
            last_request |> Option.iter (fun request -> when_at_bottom <- Some request.NextPage)
        | [] ->
            scan_exhausted <- true
            loading <- false
        | requests ->
            last_request <- Some(requests |> List.last)
            json_downloader.Request requests

    let search (kind: BeatmapSearchKind) (query: string) (page: int) : unit =
        search_with kind query page true

    let begin_search (query: string) : unit =
        unanswered_query <- None
        keys_retry <- None
        retry_page <- None
        retries <- 0
        rate_limited <- false
        scan_exhausted <- false
        dead_orders <- []
        barren_pages <- 0
        last_matching <- 0
        pages_loaded <- 0
        last_hints <- BeatmapFilters.hint_query ()
        last_signature <- BeatmapFilters.signature ()
        last_request <- None
        last_shown <- [||]

        // filtering happens on this side, so any filter at all means a much wider scan: eight pages
        // of 300 is 2400 sets, and four orderings means two pages from each. Unfiltered needs far
        // less, because everything in it is worth showing
        page_cap <- if BeatmapFilters.active_count () > 0 then 8 else 2
        match_target <- 60

        loaded.Clear()
        rebuild ()
        search BeatmapSearchKind.Exact query 0

    /// Reads more pages of the scan that is already loaded - a new search would throw away the pages
    /// it has already read, and this is what both a filter change and the Load more button need
    let resume_scan (extra_pages: int) : unit =
        if scan_exhausted then
            rebuild ()
        else
            match last_request with
            | Some request when not loading ->
                // the target has to grow as well, or a scan that already found enough would read one
                // page and stop again
                page_cap <- pages_loaded + extra_pages
                match_target <- match_target + 30
                barren_pages <- 0
                continue_from <- Some request
            | Some _ -> rebuild ()
            | None -> begin_search search_text.Value

    /// The way to force more out of the mirror when the list on screen is too short. It lives in the
    /// search row rather than beside the status line, where it is unmissable.
    let load_more_button =
        let button =
            AngledButton(
                (fun () ->
                    if loading then
                        sprintf "%s %s" Icons.REFRESH_CW (%"beatmap_browser.scanning")
                    else
                        sprintf "%s %s" Icons.PLUS (%"beatmap_browser.load_more")
                ),
                (fun () -> resume_scan 4),
                (fun () -> !*(if scan_exhausted then Palette.DARK.O1 else Palette.MAIN.O2))
            )

        // available for any list, filtered or not - it is the way to force more out of the mirror
        button.Disabled <- (fun () -> loading || scan_exhausted)
        button.TextColor <- K Colors.text_yellow_2
        button

    let statuses = statuses |> Setting.trigger(fun _ -> begin_search search_text.Value)

    let search_results =
        NavigationContainer
            .Column()
            .Position(
                Position
                    .ShrinkT(MARGIN_TOP + AngledButton.HEIGHT + SearchBox.HEIGHT + Style.PADDING * 2.0f)
                    .SliceX(WIDTH)
                    .ShrinkB(70.0f)
            )
            .With(
                Dummy(NodeType.Leaf),
                scroll_container.Position(Position.ShrinkB(30.0f)),
                EmptyState(Icons.SEARCH, %"beatmap_browser.no_results")
                    .Conditional(fun () -> not loading && result_count = 0),
                // a filtered search reads pages in the background, so it has to say so - otherwise a
                // list of two results looks broken rather than still filling up
                Text(fun () ->
                    if loading then
                        sprintf "%i %s · %s" result_count (%"beatmap_browser.results") (%"beatmap_browser.scanning")
                    elif scan_exhausted then
                        sprintf "%i %s · %s" result_count (%"beatmap_browser.results") (%"beatmap_browser.end_of_results")
                    else
                        sprintf "%i %s · %i %s" result_count (%"beatmap_browser.results") pages_loaded (%"beatmap_browser.pages")
                )
                    .Color(Colors.text_greyout)
                    .Align(Alignment.CENTER)
                    .Position(Position.SliceB(30.0f))
            )

    let filters_button =
        AngledButton(
            (fun () ->
                let count = BeatmapFilters.active_count ()

                if count = 0 then
                    sprintf "%s %s" Icons.SETTINGS %"beatmap_browser.filters"
                else
                    sprintf "%s %s (%i)" Icons.SETTINGS %"beatmap_browser.filters" count
            ),
            (fun () -> BeatmapFilterPage().Show()),
            // the button lights up when the results are being narrowed down
            (fun () -> !*(if BeatmapFilters.active_count () > 0 then Palette.MAIN.O2 else Palette.DARK.O1))
        )

    let sort_filter_buttons =
        NavigationContainer
            .Row()
            .With(
                BeatmapStatusToggle
                    .Create(%"beatmap_browser.status.ranked", 1, Colors.cyan_accent, statuses)
                    .LeanLeft(false)
                    .Position(Position.ShrinkPercentR(0.28f).GridX(1, 4, AngledButton.LEAN_AMOUNT)),
                BeatmapStatusToggle
                    .Create(%"beatmap_browser.status.qualified", 3, Colors.green_accent, statuses)
                    .Position(Position.ShrinkPercentR(0.28f).GridX(2, 4, AngledButton.LEAN_AMOUNT)),
                BeatmapStatusToggle
                    .Create(%"beatmap_browser.status.loved", 4, Colors.pink_accent, statuses)
                    .Position(Position.ShrinkPercentR(0.28f).GridX(3, 4, AngledButton.LEAN_AMOUNT)),
                BeatmapStatusToggle
                    .Create(%"beatmap_browser.status.unranked", 0, Colors.grey_2, statuses)
                    .Position(Position.ShrinkPercentR(0.28f).GridX(4, 4, AngledButton.LEAN_AMOUNT)),

                SortingDropdown
                    .Create(
                        [
                            "plays", %"beatmap_browser.sort.play_count"
                            "date", %"beatmap_browser.sort.date"
                            "difficulty", %"beatmap_browser.sort.difficulty"
                            "rating", %"beatmap_browser.sort.rating"
                            "favourites", %"beatmap_browser.sort.favourites"
                            "title", %"beatmap_browser.sort.title"
                            "artist", %"beatmap_browser.sort.artist"
                        ],
                        "Sort",
                        query_order
                        |> Setting.trigger(fun _ ->
                            begin_search search_text.Value
                            search_results.Focus(false)
                        ),
                        descending_order
                        |> Setting.trigger(fun _ ->
                            begin_search search_text.Value
                            search_results.Focus(false)
                        ),
                        "sort_mode"
                    )
                    .Position(Position.SlicePercentR(0.28f).ShrinkL(AngledButton.LEAN_AMOUNT))
            )

    let search_row =
        NavigationContainer
            .Row()
            .WrapNavigation(false)
            .With(
                SearchBox(search_text, fun (query: string) -> GameThread.defer(fun () -> begin_search query))
                    .Position(Position.ShrinkPercentR(0.44f))
                    .With(LoadingIndicator.Border(fun () -> loading)),

                // sits between the search box and the filters button, in the row that is already
                // tall enough for a button
                load_more_button.Position(Position.SlicePercentL(0.60f, 0.15f)),

                filters_button.Position(Position.SlicePercentR(0.22f).ShrinkL(AngledButton.LEAN_AMOUNT))
            )

    let header =
        NavigationContainer
            .Column()
            .WrapNavigation(false)
            .Position(Position.SliceT(MARGIN_TOP, AngledButton.HEIGHT + SearchBox.HEIGHT + Style.PADDING).SliceX(WIDTH))
            .With(
                search_row.Position(Position.SliceT(SearchBox.HEIGHT)),
                sort_filter_buttons.Position(Position.SliceB(AngledButton.HEIGHT))
            )

    // page parts are rotated around to give correct draw order for the dropdowns in the header
    override this.Content() : Widget = header

    override this.Init(parent: Widget) : unit =
        this.OnClose(fun () ->
            thumbnails.Dispose()
            BeatmapFilters.detach ()
        )

        BeatmapFilters.attach(fun () ->
            GameThread.defer(fun () ->
                rebuild ()

                // a filter change moves the goalposts for the scan, but it is one change of many while
                // the filter page is open - so the search waits half a second for the tweaking to stop
                if BeatmapFilters.signature () <> last_signature then
                    rescan_at <- clock + 500.0
            )
        )
        base.Init(parent)

    override this.Footer() : Widget =
        begin_search search_text.Value
        search_results

    override this.Header() : Widget =
        Text(%"beatmap_browser.disclaimer")
            .Align(Alignment.CENTER)
            .Position(Position.SliceB(55.0f).Translate(0.0f, -10.0f))

    override this.Update(elapsed_ms: float, moved: bool) : unit =
        json_downloader.Join()
        clock <- clock + elapsed_ms

        if rescan_at > 0.0 && clock >= rescan_at then
            rescan_at <- 0.0

            if BeatmapFilters.hint_query () <> last_hints || scan_exhausted then
                // the mirror narrows by artist and keymode, so those need a search from the top - and
                // a scan with no pages left has to start again to answer a new filter
                begin_search search_text.Value
            else
                // everything else is matched here, so more pages is all it needs
                last_signature <- BeatmapFilters.signature ()
                resume_scan 4

        match keys_retry with
        | Some request ->
            keys_retry <- None
            Logging.Debug "Mino search didn't accept the search hints, searching without them"
            loaded.Clear()
            dead_orders <- []
            barren_pages <- 0
            last_matching <- 0
            pages_loaded <- 0
            rebuild ()
            search_with request.Kind request.Query 0 false
        | None -> ()

        match unanswered_query with
        | Some query ->
            unanswered_query <- None
            search BeatmapSearchKind.Fuzzy query 0
        | None -> ()

        match retry_page with
        | Some request ->
            retry_page <- None
            json_downloader.Request [ request ]
        | None -> ()

        match continue_from with
        | Some request ->
            continue_from <- None

            // the request remembers whether it carried a `keys=` hint - re-adding it here after a
            // mirror rejected it would throw the next page away and start the search over
            search_with request.Kind request.Query (request.Page + 1) request.Hints
        | None -> ()

        base.Update(elapsed_ms, moved)

        if when_at_bottom.IsSome && scroll_container.PositionPercent > 0.9f then
            when_at_bottom.Value()
            when_at_bottom <- None

    override this.Title = %"beatmap_browser"
