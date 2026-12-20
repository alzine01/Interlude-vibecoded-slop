namespace Interlude.Features.Import.Etterna

open Percyqaz.Common
open Percyqaz.Flux.Windowing
open Percyqaz.Flux.UI
open Prelude
open Prelude.Data
open Interlude.UI

type EtternaPacksBrowserPage() =
    inherit Page()

    let WIDTH = 1400.0f
    let MARGIN_TOP = 20.0f

    let art = EtternaArt()

    // two cards per row, like the osu! import browser
    let items = GridFlowContainer<EtternaPackCard>(EtternaPackCard.HEIGHT, 2)
    do items.Spacing <- (Style.PADDING * 3.0f, Style.PADDING * 3.0f)

    let scroll_container = ScrollContainer(items, Margin = Style.PADDING)

    let query_order = Setting.simple "popularity"
    let descending_order = Setting.simple true
    let mutable when_at_bottom: (unit -> unit) option = None
    let mutable loading = false
    let mutable failed = false
    let mutable loaded_count = 0

    let json_downloader =
        { new Async.CancelQueue<string * (unit -> unit), EtternaOnlineApiResponse option * (unit -> unit)>() with
            override this.Process((url, action_at_bottom)) =
                async {
                    match! EtternaOnline.download_json_async<EtternaOnlineApiResponse>(url) with
                    | WebResult.Ok data -> return Some data, action_at_bottom
                    | _ -> return None, action_at_bottom
                }

            override this.Handle((data: EtternaOnlineApiResponse option, action_at_bottom)) =
                match data with
                | Some d ->
                    for pack in d.data do
                        items.Add(
                            EtternaPackCard(
                                pack,
                                art,
                                (fun () -> EtternaPackDetailsPage(pack, art).Show())
                            )
                        )

                        loaded_count <- loaded_count + 1

                    if d.data.Length >= 36 then
                        when_at_bottom <- Some action_at_bottom

                    loading <- false
                | None ->
                    failed <- true
                    loading <- false
        }

    let rec search (query: string) (page: int) : unit =
        loading <- true
        when_at_bottom <- None

        json_downloader.Request(
            EtternaOnline.packs_url query query_order.Value descending_order.Value page,
            (fun () -> search query (page + 1))
        )

    let begin_search (query: string) : unit =
        loaded_count <- 0
        items.Clear()
        search query 0

    override this.Focusable = items.Focusable

    override this.Content() : Widget =
        begin_search ""

        NavigationContainer
            .Column()
            .Position(
                Position.SliceX(WIDTH).ShrinkT(MARGIN_TOP + SearchBox.HEIGHT + Style.PADDING * 2.0f).ShrinkB(70.0f)
            )
            .With(
                Dummy(NodeType.Leaf),
                scroll_container,
                EmptyState(Icons.X, %"etterna_pack_browser.error")
                    .Position(Position.ShrinkT(120.0f))
                    .Conditional(fun () -> failed),
                EmptyState(Icons.SEARCH, %"etterna_pack_browser.no_results")
                    .Position(Position.ShrinkT(120.0f))
                    .Conditional(fun () -> not failed && not loading && loaded_count = 0)
            )

    override this.Header() : Widget =
        SearchBox(fun query -> GameThread.defer(fun () -> begin_search query))
            .Position(Position.SliceX(WIDTH).SliceT(SearchBox.HEIGHT).TranslateY(MARGIN_TOP))
            .With(LoadingIndicator.Border(fun () -> loading))

    override this.Init(parent: Widget) : unit =
        this.OnClose(fun () -> art.Dispose())
        base.Init(parent)

    override this.Footer() : Widget =
        Text(%"etterna_pack_browser.disclaimer")
            .Align(Alignment.CENTER)
            .Position(Position.SliceB(55.0f).Translate(0.0f, -10.0f))

    override this.Update(elapsed_ms: float, moved: bool) : unit =
        json_downloader.Join()
        base.Update(elapsed_ms, moved)

        if when_at_bottom.IsSome && scroll_container.PositionPercent > 0.9f then
            when_at_bottom.Value()
            when_at_bottom <- None

    override this.Title = %"etterna_pack_browser"
