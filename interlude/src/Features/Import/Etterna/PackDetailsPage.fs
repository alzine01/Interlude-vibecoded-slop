namespace Interlude.Features.Import.Etterna

open Percyqaz.Common
open Percyqaz.Flux.Graphics
open Percyqaz.Flux.Input
open Percyqaz.Flux.UI
open Percyqaz.Flux.Windowing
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
        urls: string list,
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

        let preview = art.Get(art_key, urls, tiny_thumb)
        ArtFill.draw bounds art art_key (art.Banner art_key) preview |> ignore

        // a wash from the bottom, where the text sits
        Gradient.fade_up bounds (Palette.shadow 185) (Palette.shadow 40)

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

/// Section headers in the accent colour, the way the osu! details page labels its sections
module private Section =

    let header (bounds: Rect) (text: string) : unit =
        Text.draw_aligned(Style.font, text, 18.0f, bounds.Left, bounds.Top, !*(Palette.ACCENT), Alignment.LEFT)
        Render.rect (Rect.FromSize(bounds.Left, bounds.Top + 26.0f, bounds.Width, 2.0f)) !*(Palette.MAIN.O1)

/// The quick facts of a song, as chips just under the banner
type private SongStatsStrip(song: EtternaOnlineSong) =
    inherit StaticWidget(NodeType.None)

    let length = EtternaSong.length_string song
    let bpm = EtternaSong.bpm_string song

    let chips =
        [ yield sprintf "%iK" (EtternaSong.keymode song)
          yield sprintf "%s %s" Icons.PLAY (song.play_count.ToString "N0")

          if length <> "" then
              yield sprintf "%s %s" Icons.CLOCK length

          if bpm <> "" then
              yield sprintf "%s %s" Icons.ACTIVITY bpm

          match EtternaSong.best_msd song with
          | Some msd -> yield sprintf "MSD %.2f" msd
          | None -> () ]

    override this.Draw() : unit =
        let bounds = this.Bounds
        let mutable x = bounds.Left

        for chip in chips do
            let width = Text.measure(Style.font, chip) * 15.0f + 22.0f
            let chip_bounds = Rect.FromSize(x, bounds.Top, width, bounds.Height)

            Render.rect chip_bounds Colors.shadow_1.O3
            CardOutline.draw chip_bounds 1.0f !*(Palette.MAIN.O1)

            Text.draw_aligned(
                Style.font,
                chip,
                15.0f,
                chip_bounds.CenterX,
                chip_bounds.CenterY - 8.0f,
                Colors.grey_1,
                Alignment.CENTER
            )

            x <- x + width + 8.0f

/// The charts of one song, with their own difficulty ratings
type private SongChartsPanel(song: EtternaOnlineSong) =
    inherit StaticWidget(NodeType.None)

    let difficulties = EtternaSong.difficulties song

    override this.Draw() : unit =
        let bounds = this.Bounds
        Section.header bounds %"etterna_pack_browser.charts"

        let mutable y = bounds.Top + 40.0f
        let row_height = 26.0f
        let fits = max 1 (int ((bounds.Bottom - y) / row_height))

        // leave room for a "+n more" line rather than cutting a row in half
        let shown =
            if difficulties.Length <= fits then difficulties.Length
            else max 1 (fits - 1)

        for difficulty in difficulties |> Array.take shown do
            let name =
                TextWrap.truncate 16.0f (bounds.Width - 200.0f) (sprintf "%iK %s" difficulty.keys (EtternaText.t difficulty.name))

            Text.draw_aligned(Style.font, name, 16.0f, bounds.Left, y, Colors.grey_1, Alignment.LEFT)

            // The rating sits beside the chart's name - at the right edge of this panel it landed on
            // top of the pack ratings column beside it
            let badge = Rect.FromSize(bounds.Left + Text.measure(Style.font, name) * 16.0f + 14.0f, y - 1.0f, 74.0f, 22.0f)
            Render.rect badge Colors.shadow_1.O3
            CardOutline.draw badge 1.0f !*(Palette.MAIN.O1)

            Text.draw_aligned(
                Style.font,
                sprintf "%.2f" difficulty.msd,
                15.0f,
                badge.CenterX,
                badge.CenterY - 8.0f,
                EtternaColours.of_msd difficulty.msd,
                Alignment.CENTER
            )

            y <- y + row_height

        if shown < difficulties.Length then
            Text.draw_aligned(
                Style.font,
                sprintf "+%i more" (difficulties.Length - shown),
                14.0f,
                bounds.Left,
                y,
                Colors.grey_2,
                Alignment.LEFT
            )

/// The song's own artwork, framed
type private SongArtworkPanel(art: EtternaArt, song: EtternaOnlineSong) =
    inherit StaticWidget(NodeType.None)

    let key = sprintf "ETTERNA_SONG_%i" song.id

    override this.Draw() : unit =
        let bounds = this.Bounds
        Section.header bounds %"etterna_pack_browser.artwork"

        let area =
            Rect.FromSize(bounds.Left, bounds.Top + 40.0f, bounds.Width, max 0.0f (bounds.Height - 40.0f))

        let width = max 0.0f (min area.Width (area.Height * 1.82f))
        let frame = Rect.FromSize(area.Left + (area.Width - width) * 0.5f, area.Top, width, width / 1.82f)

        Render.rect frame !*(Palette.MAIN.O2)

        let sprite =
            art.Get(
                key,
                EtternaOnline.image_candidates song.background song.backgroundSrcSet,
                EtternaText.t song.backgroundTinyThumb
            )

        if art.IsCrisp key then
            match sprite with
            | Some sprite -> Render.sprite frame Color.White sprite
            | None -> ()
        else
            ArtFill.glow frame sprite

        CardOutline.draw frame 2.0f !*(Palette.MAIN.O1)

/// The pack's ratings drawn as bars, so the numbers can be read at a glance
type private SkillBars(pack: EtternaOnlinePack) =
    inherit StaticWidget(NodeType.None)

    let skills = EtternaPack.skills pack

    override this.Draw() : unit =
        let bounds = this.Bounds
        Section.header (Rect.FromSize(bounds.Left, bounds.Top, bounds.Width, 30.0f)) %"etterna_pack_browser.pack_skills"

        let mutable y = bounds.Top + 42.0f
        let label_width = 105.0f
        let value_width = 58.0f
        let bar_left = bounds.Left + label_width
        let bar_width = max 40.0f (bounds.Width - label_width - value_width)

        for name, value in skills do
            let colour = EtternaColours.of_msd value

            Text.draw_aligned(Style.font, name, 15.0f, bounds.Left, y, Colors.grey_2, Alignment.LEFT)

            Text.draw_aligned(
                Style.font,
                sprintf "%.2f" value,
                15.0f,
                bounds.Right,
                y,
                colour,
                Alignment.RIGHT
            )

            let bar = Rect.FromSize(bar_left, y + 7.0f, bar_width, 7.0f)
            Render.rect bar !*(Palette.MAIN.O1)
            Render.rect (Rect.FromSize(bar.Left, bar.Top, bar.Width * min 1.0f (float32 value / 35.0f), bar.Height)) (colour.O3)

            y <- y + 27.0f

/// The pack's size, song count, plays and tags
type private PackDetailsPanel(pack: EtternaOnlinePack) =
    inherit StaticWidget(NodeType.None)

    let tags = EtternaPack.tags pack

    override this.Draw() : unit =
        let bounds = this.Bounds
        let mutable y = bounds.Top

        let header (text: string) =
            Section.header (Rect.FromSize(bounds.Left, y, bounds.Width, 30.0f)) text
            y <- y + 40.0f

        let row (label: string) (value: string) (value_color: Color) (height: float32) =
            Text.draw_aligned(Style.font, label, 15.0f, bounds.Left, y, Colors.grey_2, Alignment.LEFT)
            Text.draw_aligned(Style.font, value, 15.0f, bounds.Right, y, value_color, Alignment.RIGHT)
            y <- y + height

        header %"etterna_pack_browser.details"
        row (%"etterna_pack_browser.card.pack") (EtternaText.t pack.name) Colors.cyan_accent 28.0f

        let size = EtternaText.t pack.size

        if size <> "" then
            row (%"etterna_pack_browser.size") size Colors.grey_1 26.0f

        row (%"etterna_pack_browser.song_count") (string pack.song_count) Colors.grey_1 26.0f
        row (%"etterna_pack_browser.play_count") (pack.play_count.ToString "N0") Colors.grey_1 30.0f

        if tags.Length > 0 then
            header %"etterna_pack_browser.tags"

            for line in
                TextWrap.lines 14.0f bounds.Width (tags |> List.map (fun t -> "#" + t) |> String.concat "   ")
                |> List.truncate 3 do
                Text.draw_aligned(Style.font, line, 14.0f, bounds.Left, y, Colors.cyan_accent, Alignment.LEFT)
                y <- y + 22.0f

/// A few other songs from the same pack, so the page can be explored without going back
type private PackSongsTeaser(pack: EtternaOnlinePack, current: EtternaOnlineSong, open_song: EtternaOnlineSong -> unit) =
    inherit StaticWidget(NodeType.None)

    let mutable songs: EtternaOnlineSong list = []
    let mutable failed = false
    let mutable started = false

    override this.Init(parent: Widget) : unit =
        if not started then
            started <- true

            async {
                match! EtternaOnline.download_song_page_async(EtternaOnline.songs_url pack.id 0) with
                | WebResult.Ok page ->
                    let others =
                        page.songs
                        |> Array.filter(fun s -> s.id <> current.id)
                        |> Array.truncate 8
                        |> List.ofArray

                    GameThread.defer(fun () -> songs <- others)
                | WebResult.HttpError code ->
                    Logging.Debug "Couldn't load sibling songs of pack %i: http %i" pack.id code
                    GameThread.defer(fun () -> failed <- true)
                | WebResult.Exception err ->
                    Logging.Debug "Couldn't load sibling songs of pack %i: %O" pack.id err
                    GameThread.defer(fun () -> failed <- true)
            }
            |> Async.Start

        base.Init(parent)

    override this.Update(elapsed_ms: float, moved: bool) : unit =
        base.Update(elapsed_ms, moved)

        let bounds = this.Bounds
        let y = bounds.Top + 40.0f
        let row_height = 38.0f
        let fits = max 0 (int ((bounds.Bottom - y + 4.0f) / row_height))

        for song in songs |> List.take (min fits songs.Length) do
            let index = songs |> List.findIndex (fun s -> s.id = song.id)
            let row = Rect.FromSize(bounds.Left, y + row_height * float32 index, bounds.Width, 34.0f)

            if Mouse.hover row && Mouse.left_clicked () then
                Style.click.Play()
                open_song song

    override this.Draw() : unit =
        let bounds = this.Bounds
        Section.header (Rect.FromSize(bounds.Left, bounds.Top, bounds.Width, 30.0f)) %"etterna_pack_browser.more_from_pack"

        let start_y = bounds.Top + 40.0f
        let row_height = 38.0f
        let fits = max 0 (int ((bounds.Bottom - start_y + 4.0f) / row_height))

        if songs.IsEmpty then
            if fits > 0 then
                Text.draw_aligned(
                    Style.font,
                    (if failed then %"etterna_pack_browser.more_failed" else %"misc.loading"),
                    15.0f,
                    bounds.Left,
                    start_y + 6.0f,
                    Colors.grey_2,
                    Alignment.LEFT
                )
        else
            let mutable y = start_y

            for song in songs |> List.take (min fits songs.Length) do
                let row = Rect.FromSize(bounds.Left, y, bounds.Width, 34.0f)

                Render.rect row (if Mouse.hover row then Colors.shadow_1.O3 else Colors.shadow_1.O2)

                Text.draw_aligned(
                    Style.font,
                    TextWrap.truncate 16.0f (row.Width - 90.0f) (EtternaText.t song.name),
                    16.0f,
                    row.Left + 12.0f,
                    row.Top + 5.0f,
                    (if Mouse.hover row then Colors.white else Colors.grey_1),
                    Alignment.LEFT
                )

                match EtternaSong.best_msd song with
                | Some msd ->
                    Text.draw_aligned(
                        Style.font,
                        sprintf "%.2f" msd,
                        15.0f,
                        row.Right - 12.0f,
                        row.Top + 6.0f,
                        EtternaColours.of_msd msd,
                        Alignment.RIGHT
                    )
                | None -> ()

                y <- y + row_height

/// A single song's page, laid out like the osu! details page: hero, then a body of sections
type EtternaSongDetailsPage(pack: EtternaOnlinePack, song: EtternaOnlineSong, art: EtternaArt) =
    inherit Page()

    override this.Content() : Widget =
        let author = EtternaText.t song.author

        let stats_line =
            [
                if author <> "" then
                    yield sprintf "%s %s" %"etterna_pack_browser.card.steps_by" author

                yield sprintf "%s %s" %"etterna_pack_browser.appears_in" (EtternaText.t pack.name)
            ]
            |> String.concat "   •   "

        let artwork =
            let banner = EtternaText.t song.bannerTinyThumb
            if banner <> "" then banner else EtternaText.t song.backgroundTinyThumb

        let banner =
            BannerView(
                art,
                sprintf "ETTERNA_SONG_%i" song.id,
                EtternaOnline.image_candidates song.banner song.bannerSrcSet,
                artwork,
                EtternaText.t song.name,
                sprintf "%s %s" %"etterna_pack_browser.card.by" (EtternaText.t song.artist),
                "",
                stats_line
            )

        let download =
            AngledButton(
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
                ),
                (fun () ->
                    match EtternaPackDownload.status pack.id with
                    | EtternaDownloadStatus.Downloading -> Colors.red_accent.O3
                    | EtternaDownloadStatus.Installed -> Colors.green_accent.O3
                    | _ -> Colors.cyan.O3
                )
            )
                .Position(Position.SliceB(60.0f).SliceL(0.0f, 300.0f))

        let open_online =
            AngledButton(
                (fun () -> sprintf "%s %s" Icons.EXTERNAL_LINK %"etterna_pack_browser.open_online"),
                (fun () -> open_url (EtternaOnline.page_url pack.id)),
                (fun () -> Colors.pink.O3)
            )
                .Position(Position.SliceB(60.0f).SliceL(310.0f, 340.0f))

        let open_song (other: EtternaOnlineSong) : unit =
            EtternaSongDetailsPage(pack, other, art).Show()

        EtternaPageBackdrop(
            NavigationContainer
                .Column()
                .With(
                    // navigation focuses the first child, so it has to be something focusable
                    Dummy(NodeType.Leaf),
                    banner.Position(Position.SliceT(170.0f)),
                    SongStatsStrip(song)
                        .Position(Position.ShrinkT(182.0f).SliceT(30.0f).ShrinkL(60.0f).ShrinkR(500.0f)),
                    SongChartsPanel(song)
                        .Position(Position.ShrinkT(226.0f).ShrinkL(60.0f).ShrinkR(500.0f).SliceT(130.0f)),
                    SongArtworkPanel(art, song)
                        .Position(Position.ShrinkT(364.0f).ShrinkL(60.0f).ShrinkR(500.0f).SliceT(270.0f)),
                    PackSongsTeaser(pack, song, open_song)
                        .Position(Position.ShrinkT(642.0f).ShrinkB(80.0f).ShrinkL(60.0f).ShrinkR(500.0f)),
                    SkillBars(pack).Position(Position.ShrinkT(226.0f).SliceR(500.0f).ShrinkR(60.0f).SliceT(262.0f)),
                    PackDetailsPanel(pack)
                        .Position(Position.ShrinkT(496.0f).SliceR(500.0f).ShrinkR(60.0f).ShrinkB(80.0f)),
                    download,
                    open_online
                )
        )
            .Position(Position.DEFAULT.Shrink(60.0f, 40.0f).ShrinkB(50.0f))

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
            Colors.grey_2,
            Alignment.CENTER
        )

        let mutable y = bounds.CenterY - 20.0f

        for line in TextWrap.lines 20.0f (bounds.Width - 40.0f) message |> List.truncate 3 do
            Text.draw_aligned(Style.font, line, 20.0f, bounds.CenterX, y, Colors.grey_1, Alignment.CENTER)
            y <- y + 28.0f

        if subtitle <> "" then
            Text.draw_aligned(
                Style.font,
                TextWrap.truncate 15.0f (bounds.Width - 40.0f) subtitle,
                15.0f,
                bounds.CenterX,
                y + 10.0f,
                Colors.grey_2,
                Alignment.CENTER
            )

/// The songs of a pack, fetched a page at a time
type EtternaPackDetailsPage(pack: EtternaOnlinePack, art: EtternaArt) =
    inherit Page()

    let song_items =
        GridFlowContainer<EtternaSongCard>(EtternaSongCard.HEIGHT, 2).Spacing(Style.PADDING * 2.0f)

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
    // bumped on refresh so answers to an old request can't add duplicate rows
    let mutable generation = 0

    let json_downloader =
        { new Async.CancelQueue<(string * int * int * (unit -> unit)), (Result<EtternaSongPage, string> * int * int * (unit -> unit))>() with
            override this.Process((url, page, gen, action_at_bottom)) =
                async {
                    match! EtternaOnline.download_song_page_async(url) with
                    | WebResult.Ok data -> return Ok data, page, gen, action_at_bottom
                    | WebResult.HttpError code -> return Error(sprintf "Http error %i" code), page, gen, action_at_bottom
                    | WebResult.Exception err -> return Error(EtternaError.describe err), page, gen, action_at_bottom
                }

            override this.Handle((outcome, page, gen, action_at_bottom)) =
                if gen <> generation then
                    ()
                else
                    loading <- false

                    match outcome with
                    | Ok response ->
                        for song in response.songs do
                            song_items.Add(
                                EtternaSongCard(
                                    pack,
                                    song,
                                    art,
                                    (fun () -> EtternaSongDetailsPage(pack, song, art).Show())
                                )
                            )

                            loaded_count <- loaded_count + 1

                        if not response.skipped.IsEmpty then
                            Logging.Warn
                                "Pack %i: %i songs couldn't be read (%s)"
                                pack.id
                                response.skipped.Length
                                (String.concat "; " response.skipped)

                        if response.listed >= 50 then
                            when_at_bottom <- Some action_at_bottom
                    | Error reason ->
                        Logging.Error "Couldn't load the songs of pack %i (page %i): %s" pack.id page reason
                        retry_page <- page
                        error <- reason
        }

    let rec fetch_page (page: int) : unit =
        json_downloader.Request(
            EtternaOnline.songs_url pack.id page,
            page,
            generation,
            (fun () -> fetch_page (page + 1))
        )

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
        generation <- generation + 1
        song_items.Clear()
        fetch_page 0

    override this.Content() : Widget =
        load ()

        let banner =
            BannerView(
                art,
                sprintf "ETTERNA_PACK_%i" pack.id,
                EtternaOnline.image_candidates pack.banner_path pack.bannerSrcSet,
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
            .Position(Position.DEFAULT.Shrink(60.0f, 40.0f).ShrinkB(50.0f))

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
