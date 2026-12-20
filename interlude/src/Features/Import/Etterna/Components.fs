namespace Interlude.Features.Import.Etterna

open System.Collections.Concurrent
open System.Collections.Generic
open Percyqaz.Common
open Percyqaz.Flux.Graphics
open Percyqaz.Flux.Input
open Percyqaz.Flux.UI
open Percyqaz.Flux.Windowing
open Prelude
open Prelude.Data
open Prelude.Data.Imports
open Interlude.Content
open Interlude.UI
open Interlude.Features.Import
open Interlude.Features.Import.Osu

/// A rect's four edges - `Render.rect_edges` fills the whole rect, so each side is drawn separately
module private CardOutline =

    let draw (r: Rect) (thickness: float32) (color: Color) : unit =
        Render.rect (Rect.FromSize(r.Left, r.Top, r.Width, thickness)) color
        Render.rect (Rect.FromSize(r.Left, r.Bottom - thickness, r.Width, thickness)) color
        Render.rect (Rect.FromSize(r.Left, r.Top, thickness, r.Height)) color
        Render.rect (Rect.FromSize(r.Right - thickness, r.Top, thickness, r.Height)) color

/// Cool for easy charts, hot for hard ones - same idea as the osu! star colours
module EtternaColours =

    let of_msd (msd: float) : Color =
        if msd >= 27.0 then Colors.pink_accent
        elif msd >= 22.0 then Colors.red_accent
        elif msd >= 17.0 then Colors.yellow_accent
        elif msd >= 12.0 then Colors.green_accent
        else Colors.cyan_accent

[<RequireQualifiedAccess>]
type EtternaDownloadStatus =
    | NotDownloaded
    | Downloading
    | Installed
    | DownloadFailed

/// Pack downloads, tracked and cancellable like every other import.
/// Status is kept outside the cards so leaving and reopening the browser doesn't forget it
module EtternaPackDownload =

    let private statuses = ConcurrentDictionary<int, EtternaDownloadStatus>()
    let private progress_values = ConcurrentDictionary<int, float32>()

    let status (pack_id: int) : EtternaDownloadStatus =
        match statuses.TryGetValue pack_id with
        | true, s -> s
        | _ -> EtternaDownloadStatus.NotDownloaded

    let progress (pack_id: int) : float32 =
        match progress_values.TryGetValue pack_id with
        | true, p -> p
        | _ -> 0.0f

    let start (pack: EtternaOnlinePack) : TrackedTask =
        let cancellation = ImportCancellation()
        let task_tracking = TaskTracking.add pack.name

        task_tracking.WithCancel(fun () -> cancellation.Cancel()) |> ignore

        statuses.[pack.id] <- EtternaDownloadStatus.Downloading
        progress_values.[pack.id] <- 0.0f

        let progress_callback (p: TaskProgress) =
            match p with
            | Data.Downloading percent -> progress_values.[pack.id] <- percent
            | _ -> ()

            task_tracking.Progress <- p

        let task =
            OnlineImports.download_etterna_pack(
                pack.name,
                pack.download,
                Content.Library,
                progress_callback,
                cancellation
            )

        import_queue.Request(
            task,
            function
            | Ok result ->
                Notifications.task_feedback(
                    Icons.DOWNLOAD,
                    %"notification.install_pack",
                    [
                        pack.name
                        result.ConvertedCharts.ToString()
                        result.SkippedCharts.Length.ToString()
                    ]
                    %> "notification.install_pack.body"
                )

                Content.TriggerChartAdded(result.FirstConvertedChart)
                progress_values.[pack.id] <- 1.0f
                statuses.[pack.id] <- EtternaDownloadStatus.Installed
            | Error "Cancelled" ->
                Logging.Info "Cancelled the install of %s" pack.name
                progress_values.[pack.id] <- 0.0f
                statuses.[pack.id] <- EtternaDownloadStatus.NotDownloaded
            | Error reason ->
                Logging.Error "Error installing %s: %s" pack.name reason
                Notifications.error(%"notification.install_pack_failed", pack.name)
                statuses.[pack.id] <- EtternaDownloadStatus.DownloadFailed
        )

        task_tracking

/// Pack and song art, decoded from EtternaOnline's webp artwork and released with the page
type EtternaArt() =

    let sprites = Dictionary<string, Sprite>()
    let banner_strips = Dictionary<string, Sprite>()
    let card_strips = Dictionary<string, Sprite>()
    let crisp = HashSet<string>()
    let requested = HashSet<string>()
    let mutable disposed = false

    /// True once the real artwork has arrived - until then only the 32 pixel preview is available
    member this.IsCrisp(key: string) : bool = crisp.Contains key

    /// The artwork trimmed to a wide strip, for a page banner
    member this.Banner(key: string) : Sprite option =
        match banner_strips.TryGetValue key with
        | true, sprite -> Some sprite
        | _ -> None

    /// The artwork trimmed to a card's shape
    member this.Card(key: string) : Sprite option =
        match card_strips.TryGetValue key with
        | true, sprite -> Some sprite
        | _ -> None

    member this.Get(key: string, urls: string list, tiny_thumb: string) : Sprite option =
        match sprites.TryGetValue key with
        | true, sprite -> Some sprite
        | _ ->
            if not disposed && requested.Add key then
                async {
                    let! loaded = EtternaImages.load urls tiny_thumb

                    match loaded with
                    | Some(bitmap, is_crisp) ->
                        GameThread.defer(fun () ->
                            if disposed then
                                bitmap.Dispose()
                            else
                                if is_crisp then
                                    crisp.Add key |> ignore

                                    banner_strips.[key] <-
                                        Sprite.upload_one
                                            false
                                            LinearSampling
                                            (SpriteUpload.OfImage(key + "-banner", EtternaImages.crop_band 8.0f bitmap))

                                    card_strips.[key] <-
                                        Sprite.upload_one
                                            false
                                            LinearSampling
                                            (SpriteUpload.OfImage(key + "-card", EtternaImages.crop_band 4.0f bitmap))

                                sprites.[key] <- Sprite.upload_one false LinearSampling (SpriteUpload.OfImage(key, bitmap))
                        )
                    | None -> ()
                }
                |> Async.Start

            None

    member this.Dispose() : unit =
        disposed <- true

        for sprite in sprites.Values do
            Sprite.destroy sprite |> ignore

        for sprite in banner_strips.Values do
            Sprite.destroy sprite |> ignore

        for sprite in card_strips.Values do
            Sprite.destroy sprite |> ignore

        sprites.Clear()
        banner_strips.Clear()
        card_strips.Clear()
        crisp.Clear()

/// Smooth fades - drawn as bands they leave visible steps across the artwork
module Gradient =

    let fade_right (bounds: Rect) (from_color: Color) (to_color: Color) : unit =
        Render.rect_c
            bounds
            {
                TopLeft = from_color
                TopRight = to_color
                BottomRight = to_color
                BottomLeft = from_color
            }

    let fade_up (bounds: Rect) (from_color: Color) (to_color: Color) : unit =
        Render.rect_c
            bounds
            {
                TopLeft = to_color
                TopRight = to_color
                BottomRight = from_color
                BottomLeft = from_color
            }

/// The previews EtternaOnline inlines are 32 pixels wide, so they're only ever used as a soft glow
/// behind a solid panel - blowing them up to fill a card is what makes everything look like mush
module ArtFill =

    let glow (bounds: Rect) (sprite: Sprite option) : unit =
        Render.rect bounds !*(Palette.MAIN.O2)

        match sprite with
        | Some sprite ->
            let glow_bounds =
                Rect.FromSize(bounds.Left + bounds.Width * 0.3f, bounds.Top, bounds.Width * 0.7f, bounds.Height)

            Render.sprite glow_bounds (Color.White.O2a 220) sprite
        | None -> ()

        Render.rect (bounds.SliceB(2.0f)) !*(Palette.MAIN.O1)

    /// Full bleed artwork when it's real, otherwise a panel with a glow - never a stretched preview.
    /// `band` should be the artwork trimmed to roughly this shape, `preview` is the tiny thumbnail
    let draw (bounds: Rect) (art: EtternaArt) (key: string) (band: Sprite option) (preview: Sprite option) : bool =
        if art.IsCrisp key then
            match band with
            | Some band ->
                Render.sprite bounds Color.White band
                true
            | None ->
                Render.rect bounds !*(Palette.DARK.O2)
                false
        else
            glow bounds preview
            false

/// A coloured pill, used for tags and keymode/msd badges
module private Pill =

    let width (scale: float32) (text: string) : float32 = Text.measure(Style.font, text) * scale + 20.0f

    let draw (bounds: Rect) (fill: Color) (outline: Color) (text: string) (text_color: Color) : unit =
        Render.rect bounds fill
        CardOutline.draw bounds 1.0f outline
        Text.draw_aligned(Style.font, text, 15.0f, bounds.CenterX, bounds.CenterY - 8.0f, text_color, Alignment.CENTER)

/// The download state of a pack, shown in the corner of its card
module PackStatus =

    let label_and_colour (pack_id: int) : string * Color =
        match EtternaPackDownload.status pack_id with
        | EtternaDownloadStatus.NotDownloaded -> Icons.DOWNLOAD, Colors.white
        | EtternaDownloadStatus.Downloading ->
            sprintf "%i%%" (int (EtternaPackDownload.progress pack_id * 100.0f)), Colors.cyan_accent
        | EtternaDownloadStatus.Installed -> Icons.CHECK, Colors.green_accent
        | EtternaDownloadStatus.DownloadFailed -> Icons.X, Colors.red_accent

    let draw (bounds: Rect) (pack_id: int) : unit =
        let label, colour = label_and_colour pack_id

        Render.rect bounds Colors.shadow_2.O3

        CardOutline.draw
            bounds
            1.5f
            (match EtternaPackDownload.status pack_id with
             | EtternaDownloadStatus.NotDownloaded -> Colors.grey_2.O2
             | _ -> colour.O3)

        Text.draw_aligned(Style.font, label, 15.0f, bounds.CenterX, bounds.CenterY - 8.0f, colour, Alignment.CENTER)

/// A dark wash behind a page's content, so the page reads clearly over the menu behind it
type EtternaPageBackdrop(child: Widget) as this =
    inherit Container(NodeType.Container(fun _ -> Some(child :> ISelection)))

    do this.Add(child)

    override this.Draw() : unit =
        Render.rect this.Bounds (Colors.shadow_2.O2)
        Render.rect this.Bounds !*(Palette.DARK.O2)
        base.Draw()

/// The download button that sits in the corner of a pack card
type PackDownloadButton(pack: EtternaOnlinePack) as this =
    inherit Container(NodeType.Button(fun () -> this.Activate()))

    let mutable tracked_task: TrackedTask option = None

    member private this.Activate() : unit =
        Style.click.Play()

        match EtternaPackDownload.status pack.id with
        | EtternaDownloadStatus.Downloading ->
            match tracked_task with
            | Some task -> task.Cancel()
            | None -> ()
        | EtternaDownloadStatus.Installed -> ()
        | _ -> tracked_task <- Some(EtternaPackDownload.start pack)

    override this.Init(parent: Widget) : unit =
        this.Add(MouseListener().Button(this))
        base.Init(parent)

    override this.OnFocus(by_mouse: bool) : unit =
        base.OnFocus(by_mouse)
        Style.hover.Play()

    override this.Draw() : unit =
        base.Draw()

        let bounds = this.Bounds
        let label, colour = PackStatus.label_and_colour pack.id

        Render.rect bounds (Colors.shadow_2.O3a(if this.Focused then 230 else 190))

        CardOutline.draw
            bounds
            1.5f
            (if this.Focused then !*(Palette.ACCENT) else Colors.grey_2.O2)

        Text.draw_aligned(Style.font, label, 15.0f, bounds.CenterX, bounds.CenterY - 8.0f, colour, Alignment.CENTER)

        match EtternaPackDownload.status pack.id with
        | EtternaDownloadStatus.Downloading ->
            let progress = EtternaPackDownload.progress pack.id
            let bar = bounds.SliceB(4.0f)
            Render.rect bar Colors.shadow_2.O3
            Render.rect (bar.SliceL(bar.Width * progress)) !*(Palette.ACCENT)
        | _ -> ()

/// A pack in the browser, in the same style as the osu! import cards
type EtternaPackCard(pack: EtternaOnlinePack, art: EtternaArt, activate: unit -> unit) =
    inherit
        Container(
            NodeType.Button(fun () ->
                Style.click.Play()
                activate()
            )
        )

    let skills = EtternaPack.skills pack
    let tags = EtternaPack.tags pack

    let mutable tracked_task: TrackedTask option = None
    // the download corner of the card, where clicks start/stop a download instead of opening the pack
    let mutable status_area = Rect.Zero

    static member HEIGHT = 170.0f

    member private this.Download() : unit =
        match EtternaPackDownload.status pack.id with
        | EtternaDownloadStatus.Downloading ->
            match tracked_task with
            | Some task -> task.Cancel()
            | None -> ()
        | EtternaDownloadStatus.Installed -> ()
        | _ -> tracked_task <- Some(EtternaPackDownload.start pack)

    override this.Init(parent: Widget) : unit =
        this.Add(
            MouseListener()
                .FocusOnHover(this)
                .OnLeftClick(fun () ->
                    Style.click.Play()

                    let x, y = Mouse.pos()

                    if status_area.Contains(x, y) then
                        this.Download()
                    else
                        activate()
                )
        )

        base.Init(parent)

    override this.OnFocus(by_mouse: bool) : unit =
        base.OnFocus(by_mouse)
        Style.hover.Play()

    override this.Draw() : unit =
        base.Draw()

        let bounds = this.Bounds
        let inner = bounds.Shrink(24.0f, 18.0f)
        let text_width = inner.Width - 130.0f

        let art_key = sprintf "ETTERNA_PACK_%i" pack.id

        let preview =
            art.Get(
                art_key,
                EtternaOnline.image_candidates pack.banner_path pack.bannerSrcSet,
                EtternaText.t pack.bannerTinyThumb
            )

        let full_bleed = ArtFill.draw bounds art art_key (art.Card art_key) preview

        if full_bleed then
            // the real banner is behind the text, so wash it dark on the left where the text sits
            let intensity = if this.Focused then 90 else 125
            Gradient.fade_right bounds (Palette.shadow intensity) (Palette.shadow 0)

        // a little extra darkness at the very bottom, for the tags and size
        Render.rect (bounds.SliceB(64.0f)) (Palette.shadow (if this.Focused then 30 else 55))

        CardOutline.draw bounds 2.0f (if this.Focused then !*(Palette.ACCENT) else !*(Palette.MAIN.O1))

        Text.draw_aligned(
            Style.font,
            TextWrap.truncate 24.0f text_width (EtternaText.t pack.name),
            24.0f,
            inner.Left,
            inner.Top + 2.0f,
            Colors.white,
            Alignment.LEFT
        )

        let overall =
            match skills |> List.tryItem 0 with
            | Some(_, v) -> v
            | None -> 0.0

        let stats_line =
            sprintf
                "%s %.2f   %s %s"
                Icons.ACTIVITY
                overall
                Icons.PLAY
                (pack.play_count.ToString "N0")

        Text.draw_aligned(Style.font, stats_line, 16.0f, inner.Left, inner.Top + 40.0f, Colors.grey_1, Alignment.LEFT)

        if pack.song_count > 0 then
            Text.draw_aligned(
                Style.font,
                sprintf "%s %i" Icons.MUSIC pack.song_count,
                14.0f,
                inner.Left,
                inner.Top + 64.0f,
                Colors.grey_2,
                Alignment.LEFT
            )

        // tags along the bottom-left, size and download state on the right, sharing one row height
        let row_height = 30.0f
        let row_top = inner.Bottom - row_height
        let mutable x = inner.Left

        for tag in tags |> List.truncate 4 do
            let label = "#" + tag
            let width = Pill.width 14.0f label

            if x + width < bounds.Right - 210.0f then
                Pill.draw
                    (Rect.FromSize(x, row_top, width, row_height))
                    (Colors.cyan.O2)
                    (Colors.cyan_accent.O3)
                    label
                    Colors.cyan_accent

                x <- x + width + 8.0f

        let status_label, _ = PackStatus.label_and_colour pack.id
        let status_width = max 76.0f (Pill.width 15.0f status_label)

        status_area <- Rect.FromSize(bounds.Right - status_width - 22.0f, row_top, status_width, row_height)
        PackStatus.draw status_area pack.id

        let size = EtternaText.t pack.size

        if size <> "" then
            Text.draw_aligned(
                Style.font,
                size,
                14.0f,
                bounds.Right - 22.0f,
                row_top - 24.0f,
                Colors.grey_2,
                Alignment.RIGHT
            )

        // downloading draws a progress bar along the bottom edge
        match EtternaPackDownload.status pack.id with
        | EtternaDownloadStatus.Downloading ->
            let progress = EtternaPackDownload.progress pack.id
            let bar = bounds.SliceB(5.0f)
            Render.rect bar Colors.shadow_2.O3
            Render.rect (bar.SliceL(bar.Width * progress)) !*(Palette.ACCENT)
        | EtternaDownloadStatus.Installed -> Render.rect (bounds.SliceB(5.0f)) Colors.green_accent.O3
        | EtternaDownloadStatus.DownloadFailed -> Render.rect (bounds.SliceB(5.0f)) Colors.red_accent.O3
        | EtternaDownloadStatus.NotDownloaded -> ()

    member this.Pack = pack

/// A song inside a pack, laid out like EtternaOnline's own pack listings
type EtternaSongCard(pack: EtternaOnlinePack, song: EtternaOnlineSong, art: EtternaArt, activate: unit -> unit) =
    inherit
        Container(
            NodeType.Button(fun () ->
                Style.click.Play()
                activate()
            )
        )

    let keymode = EtternaSong.keymode song
    let best_msd = EtternaSong.best_msd song
    let length = EtternaSong.length_string song
    let bpm = EtternaSong.bpm_string song
    let title = EtternaText.t song.name
    let artist = EtternaText.t song.artist
    let author = EtternaText.t song.author
    let art_key = sprintf "ETTERNA_SONG_%i" song.id

    static member HEIGHT = 190.0f

    override this.Init(parent: Widget) : unit =
        this.Add(MouseListener().Button(this))
        base.Init(parent)

    override this.OnFocus(by_mouse: bool) : unit =
        base.OnFocus(by_mouse)
        Style.hover.Play()

    override this.Draw() : unit =
        base.Draw()

        let bounds = this.Bounds
        let inner = bounds.Shrink(24.0f, 16.0f)
        let text_width = inner.Width - 150.0f

        Render.rect bounds !*(Palette.DARK.O1)

        // the song's art fills the card, washed dark on the left so the text always reads
        let preview =
            art.Get(
                art_key,
                EtternaOnline.image_candidates song.background song.backgroundSrcSet,
                EtternaText.t song.backgroundTinyThumb
            )
        ArtFill.draw bounds art art_key (art.Card art_key) preview |> ignore

        let intensity = if this.Focused then 150 else 190
        Gradient.fade_right bounds (Palette.shadow intensity) (Palette.shadow 0)

        Render.rect (bounds.SliceB(50.0f)) (Palette.shadow (if this.Focused then 40 else 70))

        CardOutline.draw bounds 2.0f (if this.Focused then !*(Palette.ACCENT) else !*(Palette.MAIN.O1))

        Text.draw_aligned(
            Style.font,
            TextWrap.truncate 24.0f text_width title,
            24.0f,
            inner.Left,
            inner.Top,
            Colors.white,
            Alignment.LEFT
        )

        Text.draw_aligned(
            Style.font,
            TextWrap.truncate 16.0f text_width (sprintf "%s %s" %"etterna_pack_browser.card.by" artist),
            16.0f,
            inner.Left,
            inner.Top + 32.0f,
            Colors.grey_1,
            Alignment.LEFT
        )

        if author <> "" then
            Text.draw_aligned(
                Style.font,
                TextWrap.truncate 14.0f text_width (sprintf "%s %s" %"etterna_pack_browser.card.steps_by" author),
                14.0f,
                inner.Left,
                inner.Top + 56.0f,
                Colors.grey_2,
                Alignment.LEFT
            )

        // the difficulty badge in the corner, colour coded like on EtternaOnline
        let badge_text =
            match best_msd with
            | Some msd -> sprintf "%iK: %.2f" keymode msd
            | None -> sprintf "%iK" keymode

        let badge_width = Pill.width 15.0f badge_text

        let badge =
            Rect.FromSize(bounds.Right - badge_width - 20.0f, bounds.Bottom - 46.0f, badge_width, 28.0f)

        let msd_color =
            match best_msd with
            | Some msd -> EtternaColours.of_msd msd
            | None -> Colors.grey_2

        Pill.draw badge (Colors.shadow_2.O3) (msd_color.O3) badge_text msd_color

        let mutable x = inner.Left
        let stats_y = inner.Bottom - 24.0f

        let stat (text: string) (color: Color) =
            Text.draw_aligned(Style.font, text, 14.0f, x, stats_y, color, Alignment.LEFT)
            x <- x + Text.measure(Style.font, text) * 14.0f + 20.0f

        stat (sprintf "%s %s" Icons.PLAY (song.play_count.ToString "N0")) Colors.grey_1

        if length <> "" then
            stat (sprintf "%s %s" Icons.CLOCK length) Colors.grey_1

        if bpm <> "" then
            stat (sprintf "%s %s" Icons.ACTIVITY bpm) Colors.grey_1

    member this.Song = song
