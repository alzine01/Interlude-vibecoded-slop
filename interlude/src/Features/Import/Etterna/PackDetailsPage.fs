namespace Interlude.Features.Import.Etterna

open Percyqaz.Common
open Percyqaz.Flux.Graphics
open Percyqaz.Flux.UI
open Prelude
open Prelude.Data
open Interlude.UI
open Interlude.Features.Import
open Interlude.Features.Import.Osu

/// The big blurred banner at the top of a pack/song page
type private BannerView
    (
        art: EtternaArt,
        art_key: string,
        webp_url: string,
        tiny_thumb: string,
        title: string,
        subtitle: string,
        stats: string,
        tag_line: string
    ) =
    inherit StaticWidget(NodeType.None)

    override this.Draw() : unit =
        let bounds = this.Bounds
        let inner = bounds.Shrink(28.0f, 20.0f)

        let preview = art.Get(art_key, webp_url, tiny_thumb)
        ArtFill.draw bounds art art_key (art.Banner art_key) preview |> ignore

        // a wash from the bottom, where the text sits
        let bands = 8
        let band_height = bounds.Height / float32 bands

        for i in 0 .. bands - 1 do
            Render.rect
                (Rect.FromSize(bounds.Left, bounds.Bottom - band_height * float32 (i + 1), bounds.Width, band_height + 1.0f))
                (Palette.shadow (max 0 (185 - 18 * i)))

        Render.rect (bounds.SliceB(3.0f)) !*(Palette.ACCENT)

        Text.draw_aligned(
            Style.font,
            TextWrap.truncate 32.0f (inner.Width - 260.0f) title,
            32.0f,
            inner.Left,
            inner.Top,
            Colors.white,
            Alignment.LEFT
        )

        Text.draw_aligned(
            Style.font,
            TextWrap.truncate 17.0f (inner.Width - 260.0f) subtitle,
            17.0f,
            inner.Left,
            inner.Top + 42.0f,
            Colors.grey_1,
            Alignment.LEFT
        )

        if stats <> "" then
            Text.draw_aligned(Style.font, stats, 14.0f, inner.Left, inner.Top + 68.0f, Colors.grey_2, Alignment.LEFT)

        if tag_line <> "" then
            Text.draw_aligned(
                Style.font,
                TextWrap.truncate 14.0f (inner.Width - 260.0f) tag_line,
                14.0f,
                inner.Left,
                inner.Top + 90.0f,
                Colors.cyan_accent,
                Alignment.LEFT
            )

/// Play count, song count, the skill ratings and tags - the panel EtternaOnline shows beside a pack
type private PackStatsPanel(pack: EtternaOnlinePack) =
    inherit StaticWidget(NodeType.None)

    let skills = EtternaPack.skills pack
    let tags = EtternaPack.tags pack

    override this.Draw() : unit =
        let bounds = this.Bounds
        let inner = bounds.Shrink(18.0f, 16.0f)

        Render.rect bounds !*(Palette.MAIN.O3)
        Render.rect (bounds.SliceT(3.0f)) !*(Palette.ACCENT)

        let mutable y = inner.Top

        let row (label: string) (value: string) (value_color: Color) (height: float32) =
            Text.draw_aligned(Style.font, label, 15.0f, inner.Left, y, Colors.grey_2, Alignment.LEFT)
            Text.draw_aligned(Style.font, value, 15.0f, inner.Right, y, value_color, Alignment.RIGHT)
            y <- y + height

        row (%"etterna_pack_browser.play_count") (pack.play_count.ToString "N0") Colors.grey_1 30.0f
        row (%"etterna_pack_browser.song_count") (string pack.song_count) Colors.grey_1 34.0f

        for name, value in skills do
            row name (sprintf "%.2f" value) (EtternaColours.of_msd value) 28.0f

        if tags.Length > 0 then
            y <- y + 6.0f

            Text.draw_aligned(
                Style.font,
                %"etterna_pack_browser.tags",
                15.0f,
                inner.Left,
                y,
                Colors.grey_2,
                Alignment.LEFT
            )

            y <- y + 24.0f

            for line in
                TextWrap.lines 14.0f (inner.Width) (tags |> List.map (fun t -> "#" + t) |> String.concat "   ")
                |> List.truncate 3 do
                Text.draw_aligned(Style.font, line, 14.0f, inner.Left, y, Colors.cyan_accent, Alignment.LEFT)
                y <- y + 22.0f

/// Everything beside a song: its charts, then the pack's ratings and tags - EtternaOnline only
/// rates at the pack level, so those numbers belong to the pack and are labelled as such
type private SongSidePanel(pack: EtternaOnlinePack, song: EtternaOnlineSong) =
    inherit StaticWidget(NodeType.None)

    let difficulties = EtternaSong.difficulties song
    let skills = EtternaPack.skills pack
    let tags = EtternaPack.tags pack

    override this.Draw() : unit =
        let bounds = this.Bounds
        let inner = bounds.Shrink(18.0f, 16.0f)

        Render.rect bounds !*(Palette.MAIN.O3)
        Render.rect (bounds.SliceT(3.0f)) !*(Palette.ACCENT)

        let mutable y = inner.Top

        let header (text: string) =
            y <- y + 8.0f
            Text.draw_aligned(Style.font, text, 15.0f, inner.Left, y, Colors.grey_2, Alignment.LEFT)
            y <- y + 28.0f

        let row (label: string) (value: string) (value_color: Color) (height: float32) =
            Text.draw_aligned(Style.font, label, 15.0f, inner.Left, y, Colors.grey_1, Alignment.LEFT)
            Text.draw_aligned(Style.font, value, 15.0f, inner.Right, y, value_color, Alignment.RIGHT)
            y <- y + height

        header %"etterna_pack_browser.charts"

        for difficulty in difficulties do
            row
                (sprintf "%iK %s" difficulty.keys (EtternaText.t difficulty.name))
                (sprintf "%.2f" difficulty.msd)
                (EtternaColours.of_msd difficulty.msd)
                26.0f

        y <- y + 10.0f
        Render.rect (Rect.FromSize(inner.Left, y, inner.Width, 1.0f)) !*(Palette.MAIN.O1)
        y <- y + 4.0f

        header %"etterna_pack_browser.pack_skills"

        for name, value in skills do
            row name (sprintf "%.2f" value) (EtternaColours.of_msd value) 26.0f

        if tags.Length > 0 then
            header %"etterna_pack_browser.tags"

            for line in
                TextWrap.lines 14.0f inner.Width (tags |> List.map (fun t -> "#" + t) |> String.concat "   ")
                |> List.truncate 3 do
                Text.draw_aligned(Style.font, line, 14.0f, inner.Left, y, Colors.cyan_accent, Alignment.LEFT)
                y <- y + 22.0f

/// The artwork and the quick facts of a song, filling the middle of its page
type private SongArtInfoPanel(art: EtternaArt, pack: EtternaOnlinePack, song: EtternaOnlineSong) =
    inherit StaticWidget(NodeType.None)

    let key = sprintf "ETTERNA_SONG_%i" song.id

    override this.Draw() : unit =
        let bounds = this.Bounds
        let inner = bounds.Shrink(6.0f, 6.0f)

        let art_width =
            min inner.Width (max 320.0f (min (inner.Height - 190.0f) 420.0f) * 1.82f)

        let art_bounds =
            Rect.FromSize(inner.Left + (inner.Width - art_width) * 0.5f, inner.Top, art_width, art_width / 1.82f)

        Render.rect art_bounds !*(Palette.MAIN.O2)

        let sprite =
            art.Get(key, EtternaText.t song.background, EtternaText.t song.backgroundTinyThumb)

        if art.IsCrisp key then
            match sprite with
            | Some sprite -> Render.sprite art_bounds Color.White sprite
            | None -> ()
        else
            ArtFill.glow art_bounds sprite

        CardOutline.draw art_bounds 2.0f !*(Palette.MAIN.O1)

        if not (art.IsCrisp key) then
            Text.draw_aligned(
                Style.font,
                %"etterna_pack_browser.no_art",
                15.0f,
                art_bounds.CenterX,
                art_bounds.CenterY + 10.0f,
                Colors.grey_2,
                Alignment.CENTER
            )

        let mutable y = art_bounds.Bottom + 18.0f

        let row (label: string) (value: string) (colour: Color) =
            Text.draw_aligned(Style.font, label, 15.0f, inner.Left, y, Colors.grey_2, Alignment.LEFT)
            Text.draw_aligned(Style.font, value, 15.0f, inner.Right, y, colour, Alignment.RIGHT)
            y <- y + 28.0f

        row (%"etterna_pack_browser.card.steps_by") (EtternaText.t song.author) Colors.grey_1

        let length = EtternaSong.length_string song

        if length <> "" then
            row (%"etterna_pack_browser.length") length Colors.grey_1

        let bpm = EtternaSong.bpm_string song

        if bpm <> "" then
            row (%"etterna_pack_browser.bpm") bpm Colors.grey_1

        row (%"etterna_pack_browser.play_count") (song.play_count.ToString "N0") Colors.grey_1
        row (%"etterna_pack_browser.appears_in") (EtternaText.t pack.name) Colors.cyan_accent

/// A single song's page: its banner, its charts and the pack it comes from
type EtternaSongDetailsPage(pack: EtternaOnlinePack, song: EtternaOnlineSong, art: EtternaArt) =
    inherit Page()

    override this.Content() : Widget =
        let author = EtternaText.t song.author

        let stats_line =
            [
                if author <> "" then
                    yield sprintf "%s %s" %"etterna_pack_browser.card.steps_by" author

                yield sprintf "%s %s" Icons.PLAY (song.play_count.ToString "N0")

                let length = EtternaSong.length_string song

                if length <> "" then
                    yield sprintf "%s %s" Icons.CLOCK length

                let bpm = EtternaSong.bpm_string song

                if bpm <> "" then
                    yield sprintf "%s %s" Icons.ACTIVITY bpm
            ]
            |> String.concat "   •   "

        let artwork = EtternaText.t song.bannerTinyThumb

        let artwork =
            if artwork <> "" then artwork else EtternaText.t song.backgroundTinyThumb

        let banner =
            BannerView(
                art,
                sprintf "ETTERNA_SONG_%i" song.id,
                EtternaText.t song.banner,
                artwork,
                EtternaText.t song.name,
                sprintf "%s %s" %"etterna_pack_browser.card.by" (EtternaText.t song.artist),
                stats_line,
                sprintf "%s %s" %"etterna_pack_browser.appears_in" (EtternaText.t pack.name)
            )

        let buttons = Position.SliceB(70.0f).ShrinkR(400.0f).SliceB(45.0f)

        let download =
            InlaidButton(
                (fun () ->
                    match EtternaPackDownload.status pack.id with
                    | EtternaDownloadStatus.Downloading ->
                        sprintf
                            "%s %s %i%%"
                            Icons.DOWNLOAD
                            %"etterna_pack_browser.download_pack"
                            (int (EtternaPackDownload.progress pack.id * 100.0f))
                    | EtternaDownloadStatus.Installed -> sprintf "%s %s" Icons.CHECK %"etterna_pack_browser.installed"
                    | EtternaDownloadStatus.DownloadFailed -> sprintf "%s %s" Icons.X %"etterna_pack_browser.error"
                    | EtternaDownloadStatus.NotDownloaded ->
                        sprintf "%s %s" Icons.DOWNLOAD %"etterna_pack_browser.download_pack"
                ),
                (fun () ->
                    match EtternaPackDownload.status pack.id with
                    | EtternaDownloadStatus.NotDownloaded -> EtternaPackDownload.start pack |> ignore
                    | _ -> ()
                )
            )
                .Position(buttons.SliceL(0.0f, 300.0f))

        let open_online =
            InlaidButton(
                (fun () -> sprintf "%s %s" Icons.EXTERNAL_LINK %"etterna_pack_browser.open_online"),
                (fun () -> open_url (EtternaOnline.page_url pack.id))
            )
                .Position(buttons.SliceR(0.0f, 340.0f))

        EtternaPageBackdrop(
            NavigationContainer
                .Column()
                .With(
                    PackDownloadButton(pack)
                        .Position(Position.SliceT(180.0f).SliceR(180.0f).Shrink(24.0f, 24.0f)),
                    banner.Position(Position.SliceT(180.0f)),
                    SongArtInfoPanel(art, pack, song)
                        .Position(Position.ShrinkT(200.0f).ShrinkB(150.0f).ShrinkR(400.0f)),
                    download,
                    open_online,
                    SongSidePanel(pack, song)
                        .Position(Position.ShrinkT(200.0f).ShrinkB(20.0f).SliceR(380.0f))
                )
        )

    override this.Title = EtternaText.t song.name

/// A message shown in place of a list, wrapped to the space it's given so it can't run under the
/// ratings panel beside it
type private ListMessage(icon: string, message: string, subtitle: string) =
    inherit StaticWidget(NodeType.None)

    override this.Draw() : unit =
        let bounds = this.Bounds

        Text.draw_aligned(
            Style.font,
            icon,
            72.0f,
            bounds.CenterX,
            bounds.CenterY - 130.0f,
            Colors.text_greyout,
            Alignment.CENTER
        )

        let mutable y = bounds.CenterY - 20.0f

        for line in TextWrap.lines 20.0f (bounds.Width - 40.0f) message |> List.truncate 3 do
            Text.draw_aligned(Style.font, line, 20.0f, bounds.CenterX, y, Colors.text_greyout, Alignment.CENTER)
            y <- y + 28.0f

        if subtitle <> "" then
            Text.draw_aligned(
                Style.font,
                TextWrap.truncate 15.0f (bounds.Width - 40.0f) subtitle,
                15.0f,
                bounds.CenterX,
                y + 10.0f,
                Colors.text_greyout,
                Alignment.CENTER
            )

/// The songs of a pack, fetched a page at a time
type EtternaPackDetailsPage(pack: EtternaOnlinePack, art: EtternaArt) =
    inherit Page()

    let song_items =
        FlowContainer.Vertical<EtternaSongCard>(EtternaSongCard.HEIGHT, Spacing = Style.PADDING * 2.0f)

    let scroll_container = ScrollContainer(song_items, Margin = Style.PADDING)

    let mutable loading = true
    let mutable error = ""
    let mutable loaded_count = 0
    let mutable when_at_bottom: (unit -> unit) option = None
    let mutable requested = false
    // transient failures (rate limits, dropped connections) get a couple of quiet retries
    let mutable retry_page = 0
    let mutable retry_timer = 0.0f
    let mutable retries = 0

    let json_downloader =
        { new Async.CancelQueue<(string * int * (unit -> unit)), (Result<EtternaOnlineSongResponse, string> * int * (unit -> unit))>() with
            override this.Process((url, page, action_at_bottom)) =
                async {
                    match! WebServices.download_json_async<EtternaOnlineSongResponse>(url) with
                    | WebResult.Ok data -> return Ok data, page, action_at_bottom
                    | WebResult.HttpError code -> return Error(sprintf "Http error %i" code), page, action_at_bottom
                    | WebResult.Exception err -> return Error err.Message, page, action_at_bottom
                }

            override this.Handle((outcome, page, action_at_bottom)) =
                loading <- false

                match outcome with
                | Ok response ->
                    for song in response.data do
                        song_items.Add(
                            EtternaSongCard(
                                pack,
                                song,
                                art,
                                (fun () -> EtternaSongDetailsPage(pack, song, art).Show())
                            )
                        )

                        loaded_count <- loaded_count + 1

                    if response.data.Length >= 50 then
                        when_at_bottom <- Some action_at_bottom
                | Error reason ->
                    Logging.Error "Couldn't load the songs of pack %i (page %i): %s" pack.id page reason
                    retry_page <- page
                    error <- reason
        }

    let rec fetch_page (page: int) : unit =
        json_downloader.Request(EtternaOnline.songs_url pack.id page, page, (fun () -> fetch_page (page + 1)))

    let load () : unit =
        if not requested then
            requested <- true
            loading <- true
            fetch_page 0

    /// Ask EtternaOnline for the song list again, e.g. after it timed out
    let refresh () : unit =
        retries <- 0
        retry_timer <- 0.0f
        error <- ""
        loading <- true
        loaded_count <- 0
        when_at_bottom <- None
        song_items.Clear()
        fetch_page 0

    override this.Content() : Widget =
        load ()

        let banner =
            BannerView(
                art,
                sprintf "ETTERNA_PACK_%i" pack.id,
                EtternaText.t pack.banner_path,
                EtternaText.t pack.bannerTinyThumb,
                EtternaText.t pack.name,
                sprintf "%s %s   •   %s %i" Icons.MUSIC (%"etterna_pack_browser.songs") Icons.PLAY pack.play_count,
                sprintf "%s %s   •   %s %.2f" Icons.LAYERS (EtternaText.t pack.size) Icons.ACTIVITY pack.overall,
                EtternaPack.tags pack |> List.map (fun t -> "#" + t) |> String.concat "  "
            )

        EtternaPageBackdrop(
            NavigationContainer
                .Column()
                .With(
                    Dummy(NodeType.Leaf),
                    scroll_container.Position(Position.ShrinkT(200.0f).ShrinkR(340.0f).ShrinkB(20.0f)),
                    PackDownloadButton(pack)
                        .Position(Position.SliceT(180.0f).SliceR(180.0f).Shrink(24.0f, 24.0f)),
                    banner.Position(Position.SliceT(180.0f)),
                    PackStatsPanel(pack).Position(Position.ShrinkT(200.0f).ShrinkB(80.0f).SliceR(320.0f)),
                    InlaidButton(%"etterna_pack_browser.refresh", refresh)
                        .Icon(Icons.REFRESH_CW)
                        .Position(Position.ShrinkB(20.0f).SliceR(320.0f).SliceB(45.0f)),
                    ListMessage(
                        Icons.X,
                        sprintf "%s (%s)" %"etterna_pack_browser.error" error,
                        %"etterna_pack_browser.refresh_hint"
                    )
                        .Position(Position.ShrinkT(200.0f).ShrinkR(340.0f).ShrinkB(60.0f))
                        .Conditional(fun () -> error <> ""),
                    ListMessage(Icons.MUSIC, %"etterna_pack_browser.no_songs", "")
                        .Position(Position.ShrinkT(200.0f).ShrinkR(340.0f).ShrinkB(60.0f))
                        .Conditional(fun () -> error = "" && not loading && loaded_count = 0),
                    LoadingIndicator.Border(fun () -> loading)
                )
        )

    override this.Title = EtternaText.t pack.name

    override this.Update(elapsed_ms: float, moved: bool) : unit =
        json_downloader.Join()
        base.Update(elapsed_ms, moved)

        if error <> "" then
            if retries < 3 then
                retry_timer <- retry_timer + float32 elapsed_ms

                // wait a little longer each time - a rate limit needs room to clear
                if retry_timer > (1500.0f * float32 (retries + 1)) then
                    retry_timer <- 0.0f
                    retries <- retries + 1
                    error <- ""
                    loading <- true
                    fetch_page retry_page

        if when_at_bottom.IsSome && scroll_container.PositionPercent > 0.9f then
            when_at_bottom.Value()
            when_at_bottom <- None
