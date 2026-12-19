namespace Interlude.Features.Import.Osu

open System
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
        /// Fetches the next page, from the same mirror
        NextPage: unit -> unit
    }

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
    let query_order = Setting.simple "submitted_date"
    let descending_order = Setting.simple true
    let statuses = Setting.simple(Set.singleton 1)
    let mutable when_at_bottom: (unit -> unit) option = None
    let mutable loading = false

    let status_string () =
        (if statuses.Value.Contains(0) then "status=-2&status=-1&" else "")
        + (statuses.Value |> Seq.map(sprintf "status=%i") |> String.concat "&")

    let search_url (kind: BeatmapSearchKind) (query: string) (page: int) : string =
        match kind with
        | BeatmapSearchKind.Exact ->
            sprintf
                "https://catboy.best/api/v2/search?query=%s&mode=3&sort=%s:%s&limit=50&offset=%i&%s"
                (Uri.EscapeDataString(query))
                query_order.Value
                (if descending_order.Value then "desc" else "asc")
                (page * 50)
                (status_string())
        | BeatmapSearchKind.Fuzzy ->
            // no sort by default, because the mirror's relevance order is exactly what you want
            // when it's picking up a word you haven't finished typing
            sprintf
                "https://osu.direct/api/v2/search?query=%s&mode=3&limit=50&offset=%i&%s"
                (Uri.EscapeDataString(query))
                (page * 50)
                (status_string())

    /// A query the exact mirror couldn't complete, waiting to be asked of the fuzzy one
    let mutable unanswered_query: string option = None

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
                        if mapset.beatmaps |> Seq.exists(fun beatmap -> beatmap.cs >= 3 && beatmap.cs <= 10) then
                            items.Add(
                                BeatmapImportCard(
                                    mapset,
                                    (fun () -> BeatmapPackSongsPage(mapset).Show()),
                                    thumbnails.GetCard
                                )
                            )

                            result_count <- result_count + 1

                    if search_results.Length >= 50 then
                        when_at_bottom <- Some request.NextPage

                    loading <- false
                | _ ->
                    // catboy needs every word in full, so a half-typed word finds nothing there
                    // rather than show 'no results', ask the fuzzy mirror once before giving up
                    if request.Kind = BeatmapSearchKind.Exact && request.Page = 0 && request.Query.Trim() <> "" then
                        unanswered_query <- Some request.Query
                    else
                        loading <- false
        }

    let rec search (kind: BeatmapSearchKind) (query: string) (page: int) : unit =
        loading <- true
        when_at_bottom <- None

        json_downloader.Request(
            { Url = search_url kind query page
              Query = query
              Page = page
              Kind = kind
              NextPage = (fun () -> search kind query (page + 1)) }
        )

    let begin_search (query: string) : unit =
        unanswered_query <- None
        search BeatmapSearchKind.Exact query 0
        items.Clear()
        result_count <- 0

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
                            "play_count", %"beatmap_browser.sort.play_count"
                            "submitted_date", %"beatmap_browser.sort.date"
                            "beatmaps.difficulty_rating", %"beatmap_browser.sort.difficulty"
                            "favourite_count", %"beatmap_browser.sort.favourites"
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

    let header =
        NavigationContainer
            .Column()
            .WrapNavigation(false)
            .Position(Position.SliceT(MARGIN_TOP, AngledButton.HEIGHT + SearchBox.HEIGHT + Style.PADDING).SliceX(WIDTH))
            .With(
                SearchBox(search_text, fun (query: string) -> GameThread.defer(fun () -> begin_search query))
                    .Position(Position.SliceT(SearchBox.HEIGHT))
                    .With(LoadingIndicator.Border(fun () -> loading)),

                sort_filter_buttons.Position(Position.SliceB(AngledButton.HEIGHT))
            )

    // page parts are rotated around to give correct draw order for the dropdowns in the header
    override this.Content() : Widget = header

    override this.Init(parent: Widget) : unit =
        this.OnClose(fun () -> thumbnails.Dispose())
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

        match unanswered_query with
        | Some query ->
            unanswered_query <- None
            search BeatmapSearchKind.Fuzzy query 0
        | None -> ()

        base.Update(elapsed_ms, moved)

        if when_at_bottom.IsSome && scroll_container.PositionPercent > 0.9f then
            when_at_bottom.Value()
            when_at_bottom <- None

    override this.Title = %"beatmap_browser"
