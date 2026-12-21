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

    /// The mirrors' own names for the orderings they can do. Community rating is not one of them, so it
    /// is sorted here instead - over the results that have been loaded so far.
    let server_order (order: string) : string =
        match order with
        | "plays" -> "play_count"
        | "favourites" -> "favourite_count"
        | "difficulty" -> "beatmaps.difficulty_rating"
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

    let search_url (use_hints: bool) (kind: BeatmapSearchKind) (query: string) (page: int) : string =
        let query =
            if use_hints then
                (query + " " + BeatmapFilters.hint_query ()).Trim()
            else
                query

        match kind with
        | BeatmapSearchKind.Exact ->
            sprintf
                "https://catboy.best/api/v2/search?query=%s&mode=3&sort=%s:%s&limit=50&offset=%i&%s%s"
                (Uri.EscapeDataString(query))
                (server_order query_order.Value)
                (if descending_order.Value then "desc" else "asc")
                (page * 50)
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

    /// Redraws the grid from the sets that have been loaded, applying the filters and the ordering
    let rebuild () : unit =
        items.Clear()

        let visible =
            loaded
            |> Seq.filter BeatmapFilters.matches
            |> fun sets ->
                if query_order.Value = "rating" then
                    let by_rating = sets |> Seq.sortBy BeatmapFilters.rating
                    if descending_order.Value then Seq.rev by_rating else by_rating
                else
                    sets
            |> Array.ofSeq

        result_count <- visible.Length

        for mapset in visible do
            items.Add(BeatmapImportCard(mapset, (fun () -> BeatmapDetailsPage(mapset).Show()), thumbnails.GetCard))

    /// A query the exact mirror couldn't complete, waiting to be asked of the fuzzy one
    let mutable unanswered_query: string option = None

    /// A page to ask for next, when the one that arrived had nothing matching - done in Update so the
    /// download queue's handler never re-enters the search itself
    let mutable continue_from: BeatmapSearch option = None

    /// A search to repeat without its `keys=` hint, for a mirror that doesn't understand it
    let mutable keys_retry: BeatmapSearch option = None

    /// How many pages of results the current search has pulled in, and the hint it was asked with
    let mutable pages_loaded = 0
    let mutable last_hints = ""

    let json_downloader =
        { new Async.CancelQueue<BeatmapSearch, MinoBeatmapSearch option * BeatmapSearch>() with
            override this.Process(request: BeatmapSearch) =
                async {
                    match! WebServices.download_json_async(request.Url) with
                    | WebResult.Ok(data: MinoBeatmapSearch) -> return Some data, request
                    | WebResult.HttpError 429 ->
                        Logging.Error("Mino rate limit hit")
                        Threading.Thread.Sleep(60000)
                        return None, request
                    | WebResult.HttpError code ->
                        Logging.Error "Mino API returned code %i" code
                        return None, request
                    | WebResult.Exception err ->
                        Logging.Error "Error getting Mino data from '%s': %O" request.Url err
                        return None, request
                }

            override this.Handle((data: MinoBeatmapSearch option, request: BeatmapSearch)) =
                match data with
                | Some search_results when search_results.Length > 0 ->
                    for mapset in search_results do
                        if BeatmapFilters.mania mapset |> Array.isEmpty |> not then
                            loaded.Add mapset

                    pages_loaded <- pages_loaded + 1
                    rebuild ()

                    let matching = loaded |> Seq.filter BeatmapFilters.matches |> Seq.length

                    // A filter can leave a page of 50 with only a few matches, so keep asking for pages
                    // rather than showing a list that is 4 entries long. When the mirror isn't applying
                    // any of the filters itself it's worth digging a lot deeper.
                    let page_limit = if request.Hints then 8 else 12

                    if BeatmapFilters.active_count () > 0 && matching < 30 && pages_loaded < page_limit then
                        continue_from <- Some request
                    else
                        when_at_bottom <- Some request.NextPage

                    loading <- false
                | _ ->
                    if request.Hints && request.Page = 0 then
                        // that mirror doesn't understand `keys=`, so ask again without it and let the
                        // results be filtered here instead
                        keys_retry <- Some request
                    // catboy needs every word in full, so a half-typed word finds nothing there
                    // rather than show 'no results', ask the fuzzy mirror once before giving up
                    elif request.Kind = BeatmapSearchKind.Exact && request.Page = 0 && request.Query.Trim() <> "" then
                        unanswered_query <- Some request.Query
                    else
                        loading <- false
        }

    let rec search_with (kind: BeatmapSearchKind) (query: string) (page: int) (use_hints: bool) : unit =
        loading <- true
        when_at_bottom <- None

        json_downloader.Request(
            { Url = search_url use_hints kind query page
              Query = query
              Page = page
              Kind = kind
              Hints = use_hints
              NextPage = (fun () -> search_with kind query (page + 1) use_hints) }
        )

    let search (kind: BeatmapSearchKind) (query: string) (page: int) : unit =
        search_with kind query page true

    let begin_search (query: string) : unit =
        unanswered_query <- None
        keys_retry <- None
        pages_loaded <- 0
        last_hints <- BeatmapFilters.hint_query ()
        loaded.Clear()
        rebuild ()
        search BeatmapSearchKind.Exact query 0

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
                scroll_container,
                EmptyState(Icons.SEARCH, %"beatmap_browser.no_results")
                    .Conditional(fun () -> not loading && result_count = 0)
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
                    .Position(Position.ShrinkPercentR(0.22f))
                    .With(LoadingIndicator.Border(fun () -> loading)),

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
                // the keymode is the one filter the mirror can also apply, so changing it means
                // asking again; the others only narrow what has already been loaded
                if BeatmapFilters.hint_query () <> last_hints then
                    begin_search search_text.Value
                else
                    rebuild ()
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

        match keys_retry with
        | Some request ->
            keys_retry <- None
            Logging.Debug "Mino search didn't accept the search hints, searching without them"
            loaded.Clear()
            pages_loaded <- 0
            rebuild ()
            search_with request.Kind request.Query 0 false
        | None -> ()

        match unanswered_query with
        | Some query ->
            unanswered_query <- None
            search BeatmapSearchKind.Fuzzy query 0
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
