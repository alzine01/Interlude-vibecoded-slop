namespace Interlude.Features.Import.Osu

open System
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

/// Text that has to be fitted into a fixed space, since the engine has no text reflow
module TextWrap =

    let private wrap (scale: float32) (max_width: float32) (text: string) : string list =
        let words = text.Split([| ' '; '\r'; '\t' |], StringSplitOptions.RemoveEmptyEntries)

        if words.Length = 0 then
            [ "" ]
        else
            let lines = ResizeArray<string>()
            let mutable current = ""

            for word in words do
                let candidate = if current = "" then word else current + " " + word

                if current = "" || Text.measure(Style.font, candidate) * scale <= max_width then
                    current <- candidate
                else
                    lines.Add current
                    current <- word

            if current <> "" then lines.Add current

            List.ofSeq lines

    /// Shortens text with an ellipsis until it fits within max_width at the given scale
    let truncate (scale: float32) (max_width: float32) (text: string) : string =
        if Text.measure(Style.font, text) * scale <= max_width then
            text
        else
            let fits (length: int) =
                Text.measure(Style.font, text.Substring(0, length) + "...") * scale <= max_width

            let mutable cut = text.Length - 1

            while cut > 0 && not (fits cut) do
                cut <- cut - 1

            if cut = 0 then "" else text.Substring(0, cut) + "..."

    /// Splits a line into plain text and url segments, so links can be coloured and clicked
    let link_segments (text: string) : (string * bool) list =
        let segments = ResizeArray<string * bool>()
        let lower = text.ToLowerInvariant()
        let mutable i = 0

        while i < text.Length do
            let http = lower.IndexOf("http://", i)
            let https = lower.IndexOf("https://", i)

            let url_at =
                if http < 0 then https
                elif https < 0 then http
                else min http https

            if url_at < 0 then
                segments.Add((text.Substring i, false))
                i <- text.Length
            else
                if url_at > i then
                    segments.Add((text.Substring(i, url_at - i), false))

                let mutable url_end = url_at

                while url_end < text.Length && text.[url_end] <> ' ' && text.[url_end] <> '\t' do
                    url_end <- url_end + 1

                // punctuation at the end of a sentence isn't part of the link
                let is_punctuation (c: char) = c = '.' || c = ',' || c = ')'
                let mutable link_end = url_end

                while link_end > url_at && is_punctuation text.[link_end - 1] do
                    link_end <- link_end - 1

                segments.Add((text.Substring(url_at, link_end - url_at), true))

                if link_end < url_end then
                    segments.Add((text.Substring(link_end, url_end - link_end), false))

                i <- url_end

        List.ofSeq segments

    /// Splits text into lines that fit within max_width, at the given font scale, keeping the line
    /// breaks the author wrote. The engine has no text reflow, so descriptions and comments are laid out manually.
    let lines (scale: float32) (max_width: float32) (text: string) : string list =
        text.Split('\n')
        |> Array.collect(fun paragraph -> wrap scale max_width paragraph |> Array.ofList)
        |> List.ofArray

/// Drawing helpers for the search result cards
module CardChrome =

    /// Draws a rect's four edges - `Render.rect_edges` fills the whole rect, so each side is drawn separately
    let outline (r: Rect) (thickness: float32) (color: Color) : unit =
        Render.rect (Rect.FromSize(r.Left, r.Top, r.Width, thickness)) color
        Render.rect (Rect.FromSize(r.Left, r.Bottom - thickness, r.Width, thickness)) color
        Render.rect (Rect.FromSize(r.Left, r.Top, thickness, r.Height)) color
        Render.rect (Rect.FromSize(r.Right - thickness, r.Top, thickness, r.Height)) color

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

type BeatmapDownloadStatus =
    | NotDownloaded
    | Downloading
    | Installed
    | DownloadFailed

module BeatmapDownload =

    /// Downloads, converts and installs a beatmapset, reporting progress and outcome.
    /// The task it returns can be cancelled by the user, from the details page or the import queue
    let start
        (data: MinoBeatmapSet)
        (set_status: BeatmapDownloadStatus -> unit)
        (set_progress: float32 -> unit)
        : TrackedTask =

        set_status Downloading
        set_progress 0.0f

        let cancellation = ImportCancellation()
        let task_tracking = TaskTracking.add data.title

        task_tracking.WithCancel(fun () -> cancellation.Cancel()) |> ignore

        let progress_callback =
            fun p ->
                match p with
                | Data.Downloading percent -> set_progress percent
                | _ -> ()

                task_tracking.Progress <- p

        let task =
            OnlineImports.download_osu_set(
                sprintf "https://catboy.best/d/%in" data.id,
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
                    %"notification.install_song",
                    [
                        data.title
                        result.ConvertedCharts.ToString()
                        result.SkippedCharts.Length.ToString()
                    ]
                    %> "notification.install_song.body"
                )

                Content.TriggerChartAdded(result.FirstConvertedChart)
                set_progress 1.0f
                set_status Installed
            | Error "Cancelled" ->
                Logging.Info "Cancelled the import of %s" data.title
                set_progress 0.0f
                set_status NotDownloaded
            | Error reason ->
                Logging.Error "Error importing %s: %s" data.title reason
                Notifications.error(%"notification.install_song_failed", data.title)
                set_status DownloadFailed
        )

        task_tracking

/// Star rating -> colour, cool for easy charts and hot for hard ones
module DifficultyColour =

    let private colours =
        [|
            0xFF_55C8FFu // light blue
            0xFF_43E0DFu // cyan
            0xFF_43EF70u // green
            0xFF_C3F05Du // lime
            0xFF_FFE670u // yellow
            0xFF_FFB35Cu // orange
            0xFF_FF855Cu // salmon
            0xFF_FF5D79u // red-pink
            0xFF_FF5DC8u // pink
            0xFF_D06CFFu // purple
        |]

    let of_stars (stars: float) : Color =
        let index = int (Math.Floor stars) |> max 0 |> min (colours.Length - 1)
        Color.FromArgb(int colours.[index])

/// Ranked/qualified/loved/graveyard, drawn the same way on search cards and beatmap pages
module BeatmapStatusBadge =

    /// Icon + text, then the two colours the badge is drawn with
    let of_status (status: string) : string * Color * Color =
        match status with
        | "ranked"
        | "approved" -> sprintf "%s %s" Icons.CHECK %"beatmap_browser.status.ranked", Colors.cyan, Colors.cyan_accent
        | "qualified" ->
            sprintf "%s %s" Icons.CLOCK %"beatmap_browser.status.qualified", Colors.green, Colors.green_accent
        | "loved" -> sprintf "%s %s" Icons.HEART_ON %"beatmap_browser.status.loved", Colors.pink, Colors.pink_accent
        | "pending" -> sprintf "%s %s" Icons.EYE %"beatmap_browser.status.pending", Colors.grey_2, Colors.grey_1
        | "wip" -> sprintf "%s %s" Icons.EDIT_2 %"beatmap_browser.status.wip", Colors.grey_2, Colors.grey_1
        | _ -> sprintf "%s %s" Icons.X %"beatmap_browser.status.graveyard", Colors.grey_2, Colors.grey_1

/// Cover art thumbnails for the search results, fetched lazily and released with the page
type BeatmapThumbnails() =

    let sprites = System.Collections.Generic.Dictionary<int, Sprite>()
    let cards = System.Collections.Generic.Dictionary<int, Sprite>()
    let requested_thumbnails = System.Collections.Generic.HashSet<int>()
    let requested_cards = System.Collections.Generic.HashSet<int>()
    let mutable disposed = false

    member this.Get(beatmapset_id: int) : Sprite option =
        match sprites.TryGetValue beatmapset_id with
        | true, sprite -> Some sprite
        | _ ->
            if not disposed && requested_thumbnails.Add beatmapset_id then
                async {
                    let! bitmap = OsuImages.get_thumbnail beatmapset_id

                    match bitmap with
                    | Some bitmap ->
                        GameThread.defer(fun () ->
                            if disposed then
                                bitmap.Dispose()
                            else
                                sprites.[beatmapset_id] <-
                                    Sprite.upload_one
                                        false
                                        LinearSampling
                                        (SpriteUpload.OfImage(sprintf "OSU_THUMBNAIL_%i" beatmapset_id, bitmap))
                        )
                    | None -> ()
                }
                |> Async.Start

            None

    member this.GetCard(beatmapset_id: int) : Sprite option =
        match cards.TryGetValue beatmapset_id with
        | true, sprite -> Some sprite
        | _ ->
            if not disposed && requested_cards.Add beatmapset_id then
                async {
                    let! bitmap = OsuImages.get_card beatmapset_id

                    match bitmap with
                    | Some bitmap ->
                        GameThread.defer(fun () ->
                            if disposed then
                                bitmap.Dispose()
                            else
                                cards.[beatmapset_id] <-
                                    Sprite.upload_one
                                        false
                                        LinearSampling
                                        (SpriteUpload.OfImage(sprintf "OSU_CARD_ART_%i" beatmapset_id, bitmap))
                        )
                    | None -> ()
                }
                |> Async.Start

            None

    member this.Dispose() : unit =
        disposed <- true

        for sprite in sprites.Values do
            Sprite.destroy sprite |> ignore

        for sprite in cards.Values do
            Sprite.destroy sprite |> ignore

        sprites.Clear()
        cards.Clear()

type private BeatmapImportCard
    (data: MinoBeatmapSet, activate: unit -> unit, get_art: int -> Sprite option) =
    inherit
        Container(
            NodeType.Button(fun () ->
                Style.click.Play()
                activate()
            )
        )

    let status_text, fill, border = BeatmapStatusBadge.of_status data.status

    let beatmaps =
        data.beatmaps
        |> Array.filter(fun bm -> bm.mode = "mania")
        |> Array.sortBy(fun bm -> bm.difficulty_rating)

    let keymodes_string =
        let modes =
            beatmaps
            |> Array.map(fun bm -> int bm.cs)
            |> Array.filter(fun k -> k >= 3 && k <= 10)
            |> Array.distinct
            |> Array.sort

        if modes.Length = 0 then ""
        elif modes.Length > 3 then sprintf "%i-%iK" modes.[0] modes.[modes.Length - 1]
        else modes |> Array.map(sprintf "%iK") |> String.concat ", "

    let played_string = sprintf "%s %s" Icons.PLAY (data.play_count.ToString "N0")
    let favourited_string = sprintf "%s %s" Icons.HEART (data.favourite_count.ToString "N0")

    static member HEIGHT = 196.0f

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
        let text_width = inner.Width - 40.0f

        // the cover art fills the card, with the lightest possible wash so it stays visible in both modes
        Render.rect bounds (!*(Palette.DARK.O1))

        match get_art data.id with
        | Some sprite -> Render.sprite bounds Color.White sprite
        | None -> ()

        // a gradient from the left, where the text sits, leaving the art clear on the right.
        // hovering simply lifts the wash so the art brightens instead of being covered up
        let intensity = if this.Focused then 115 else 155

        Gradient.fade_right bounds (Palette.shadow intensity) (Palette.shadow 0)

        Render.rect (bounds.SliceB(54.0f)) (Palette.shadow (if this.Focused then 40 else 70))

        CardChrome.outline bounds 2.0f (if this.Focused then !*(Palette.ACCENT) else !*(Palette.MAIN.O1))

        Text.draw_aligned(
            Style.font,
            TextWrap.truncate 26.0f text_width data.title,
            26.0f,
            inner.Left,
            inner.Top,
            Colors.white,
            Alignment.LEFT
        )

        Text.draw_aligned(
            Style.font,
            TextWrap.truncate 19.0f text_width (sprintf "%s %s" %"beatmap_browser.card.by" data.artist),
            19.0f,
            inner.Left,
            inner.Top + 36.0f,
            Colors.grey_1,
            Alignment.LEFT
        )

        Text.draw_aligned(
            Style.font,
            TextWrap.truncate
                16.0f
                text_width
                (sprintf "%s %s   •   %s" %"beatmap_browser.card.mapped_by" data.creator keymodes_string),
            16.0f,
            inner.Left,
            inner.Top + 64.0f,
            Colors.grey_2,
            Alignment.LEFT
        )

        Text.draw_aligned(Style.font, played_string, 16.0f, inner.Left, inner.Top + 92.0f, Colors.grey_1, Alignment.LEFT)

        // the pack's headline numbers, like the stats EtternaOnline puts on a pack card
        let star_range =
            if beatmaps.Length = 0 then
                ""
            else
                sprintf
                    "%s %.2f - %.2f"
                    Icons.STAR
                    (beatmaps |> Array.map _.difficulty_rating |> Array.min)
                    beatmaps.[beatmaps.Length - 1].difficulty_rating

        if star_range <> "" then
            Text.draw_aligned(
                Style.font,
                star_range,
                16.0f,
                inner.Right - 12.0f,
                inner.Top + 92.0f,
                Colors.grey_1,
                Alignment.RIGHT
            )

        Text.draw_aligned(
            Style.font,
            sprintf "%s %i" Icons.LAYERS beatmaps.Length,
            16.0f,
            inner.Right - 12.0f,
            inner.Top + 64.0f,
            Colors.grey_2,
            Alignment.RIGHT
        )

        Text.draw_aligned(
            Style.font,
            favourited_string,
            16.0f,
            inner.Left + 16.0f + Text.measure(Style.font, played_string) * 16.0f,
            inner.Top + 92.0f,
            Colors.grey_1,
            Alignment.LEFT
        )

        // status + one little bar per difficulty, coloured by its star rating
        let pill_width = Text.measure(Style.font, status_text) * 15.0f + 26.0f
        let pill = Rect.FromSize(inner.Left, inner.Bottom - 28.0f, pill_width, 28.0f)

        Render.rect pill (!*(Palette.DARK_100))
        Render.rect pill (fill.O1)
        CardChrome.outline pill 1.0f (fill.O3)
        Text.draw_aligned(Style.font, status_text, 15.0f, pill.CenterX, pill.Top + 6.0f, border, Alignment.CENTER)

        let mutable x = pill.Right + 14.0f

        for bm in beatmaps |> Array.truncate 18 do
            Render.rect (Rect.FromSize(x, pill.Top + 6.0f, 8.0f, 16.0f)) (DifficultyColour.of_stars bm.difficulty_rating)
            x <- x + 11.0f

type SortingDropdown =

    static member Create
        (options: (string * string) seq, label: string, setting: Setting<string>, reverse: Setting<bool>, bind: Hotkey)
        =

        let mutable display_value =
            Seq.find (fun (id, _) -> id = setting.Value) options |> snd

        let dropdown_wrapper =
            DropdownWrapper(fun d -> Position.SliceT(d.Height + 60.0f).ShrinkT(60.0f).Shrink(Style.PADDING, 0.0f))

        let toggle_dropdown () =
            dropdown_wrapper.Toggle(fun () ->
                Dropdown
                    {
                        Items = options
                        ColorFunc = K Colors.text
                        Setting =
                            setting
                            |> Setting.trigger(fun v ->
                                display_value <- Seq.find (fun (id, _) -> id = v) options |> snd
                            )
                    }
            )

        let LABEL_AREA_SIZE = 120.0f

        NavigationContainer
            .Row()
            .WrapNavigation(false)
            .With(
                AngledButton(label + ":", toggle_dropdown, Palette.MAIN.O2)
                    .Hotkey(bind)
                    .Position(Position.SliceL(LABEL_AREA_SIZE)),

                AngledButton(
                    (fun () ->
                        sprintf
                            "%s %s"
                            display_value
                            (if reverse.Value then Icons.CHEVRONS_DOWN else Icons.CHEVRONS_UP)
                    ),
                    (fun () -> reverse.Value <- not reverse.Value),
                    Palette.DARK.O2
                )
                    .LeanRight(false)
                    .Position(Position.ShrinkL(LABEL_AREA_SIZE + AngledButton.LEAN_AMOUNT)),

                dropdown_wrapper
            )

/// Download state per beatmapset, kept outside the pages so it isn't forgotten when you navigate away
module BeatmapDownloadTracker =

    let private statuses = System.Collections.Concurrent.ConcurrentDictionary<int, BeatmapDownloadStatus>()
    let private progress_values = System.Collections.Concurrent.ConcurrentDictionary<int, float32>()

    let status (set_id: int) : BeatmapDownloadStatus =
        match statuses.TryGetValue set_id with
        | true, s -> s
        | _ -> NotDownloaded

    let progress (set_id: int) : float32 =
        match progress_values.TryGetValue set_id with
        | true, p -> p
        | _ -> 0.0f

    let start (data: MinoBeatmapSet) : TrackedTask =
        BeatmapDownload.start
            data
            (fun status -> statuses.[data.id] <- status)
            (fun progress -> progress_values.[data.id] <- progress)

/// A dark wash behind a page's content, so the page reads clearly over the menu behind it
type PageBackdrop(child: Widget) as this =
    inherit Container(NodeType.Container(fun _ -> Some(child :> ISelection)))

    do this.Add(child)

    override this.Draw() : unit =
        Render.rect this.Bounds (Colors.shadow_2.O2)
        Render.rect this.Bounds !*(Palette.DARK.O2)
        base.Draw()

/// The download button on a pack page - the same behaviour as the button on the osu! details page
type BeatmapPackDownloadButton(data: MinoBeatmapSet) as this =
    inherit Container(NodeType.Button(fun () -> this.Activate()))

    let mutable tracked_task: TrackedTask option = None

    member private this.Activate() : unit =
        Style.click.Play()

        match BeatmapDownloadTracker.status data.id with
        | Downloading ->
            match tracked_task with
            | Some task -> task.Cancel()
            | None -> ()
        | Installed -> ()
        | _ -> tracked_task <- Some(BeatmapDownloadTracker.start data)

    member private this.Label : string =
        match BeatmapDownloadTracker.status data.id with
        | NotDownloaded -> Icons.DOWNLOAD
        | Downloading -> sprintf "%i%%" (int (BeatmapDownloadTracker.progress data.id * 100.0f))
        | Installed -> Icons.CHECK
        | DownloadFailed -> Icons.X

    member private this.LabelColor : Color =
        match BeatmapDownloadTracker.status data.id with
        | NotDownloaded -> Colors.white
        | Downloading -> Colors.cyan_accent
        | Installed -> Colors.green_accent
        | DownloadFailed -> Colors.red_accent

    override this.Init(parent: Widget) : unit =
        this.Add(MouseListener().Button(this))
        base.Init(parent)

    override this.Draw() : unit =
        base.Draw()

        let bounds = this.Bounds

        Render.rect bounds (Colors.shadow_2.O3a(if this.Focused then 230 else 190))

        CardChrome.outline
            bounds
            1.5f
            (if this.Focused then !*(Palette.ACCENT) else Colors.grey_2.O2)

        Text.draw_aligned(
            Style.font,
            this.Label,
            15.0f,
            bounds.CenterX,
            bounds.CenterY - 11.0f,
            this.LabelColor,
            Alignment.CENTER
        )

    override this.OnFocus(by_mouse: bool) : unit =
        base.OnFocus(by_mouse)
        Style.hover.Play()

/// One difficulty of a beatmapset, laid out like EtternaOnline's song rows
type BeatmapDifficultyRow
    (data: MinoBeatmapSet, beatmap: MinoBeatmap, activate: unit -> unit, get_art: int -> Sprite option) =
    inherit
        Container(
            NodeType.Button(fun () ->
                Style.click.Play()
                activate()
            )
        )

    let keymode = int beatmap.cs
    let stars = beatmap.difficulty_rating
    // osu! has no MSD ratings, so its rows show a plain star rating - the keymode gets its own pill
    let badge_text = sprintf "%s %.2f" Icons.STAR stars
    let keymode_text = sprintf "%iK" keymode

    static member HEIGHT = 96.0f

    override this.Init(parent: Widget) : unit =
        this.Add(MouseListener().Button(this))
        base.Init(parent)

    override this.OnFocus(by_mouse: bool) : unit =
        base.OnFocus(by_mouse)
        Style.hover.Play()

    override this.Draw() : unit =
        base.Draw()

        let bounds = this.Bounds
        let art_width = bounds.Height * 1.7f
        let art_bounds = Rect.FromSize(bounds.Left, bounds.Top, art_width, bounds.Height)

        let inner =
            Rect.FromSize(art_bounds.Right + 16.0f, bounds.Top, bounds.Width - art_width - 32.0f, bounds.Height)

        Render.rect bounds (!*(if this.Focused then Palette.MAIN.O3 else Palette.MAIN.O2))

        match get_art data.id with
        | Some sprite -> Render.sprite art_bounds Color.White sprite
        | None -> Render.rect art_bounds Colors.shadow_2.O3

        CardChrome.outline
            bounds
            2.0f
            (if this.Focused then !*(Palette.ACCENT) else !*(Palette.MAIN.O1))

        let badge_width = Text.measure(Style.font, badge_text) * 15.0f + 24.0f

        let badge =
            Rect.FromSize(bounds.Right - badge_width - 18.0f, bounds.Top + 16.0f, badge_width, 26.0f)

        let badge_colour = DifficultyColour.of_stars stars

        Render.rect badge Colors.shadow_2.O3
        CardChrome.outline badge 1.0f (badge_colour.O3)
        Text.draw_aligned(Style.font, badge_text, 15.0f, badge.CenterX, badge.Top + 5.0f, badge_colour, Alignment.CENTER)

        let keymode_width = Text.measure(Style.font, keymode_text) * 14.0f + 20.0f

        let keymode_pill =
            Rect.FromSize(badge.Left - keymode_width - 8.0f, badge.Top, keymode_width, 26.0f)

        Render.rect keymode_pill Colors.shadow_2.O3
        CardChrome.outline keymode_pill 1.0f Colors.grey_2.O2
        Text.draw_aligned(Style.font, keymode_text, 14.0f, keymode_pill.CenterX, keymode_pill.Top + 5.0f, Colors.grey_1, Alignment.CENTER)

        let text_width = inner.Width - badge_width - keymode_width - 48.0f

        Text.draw_aligned(
            Style.font,
            TextWrap.truncate 19.0f text_width beatmap.version,
            19.0f,
            inner.Left,
            inner.Top + 12.0f,
            Colors.white,
            Alignment.LEFT
        )

        Text.draw_aligned(
            Style.font,
            TextWrap.truncate 15.0f text_width (sprintf "%s %s" %"beatmap_browser.card.by" data.artist),
            15.0f,
            inner.Left,
            inner.Top + 38.0f,
            Colors.grey_1,
            Alignment.LEFT
        )

        Text.draw_aligned(
            Style.font,
            TextWrap.truncate 14.0f text_width (sprintf "%s %s" %"beatmap_browser.card.mapped_by" data.creator),
            14.0f,
            inner.Left,
            inner.Top + 58.0f,
            Colors.grey_2,
            Alignment.LEFT
        )

        // install state, shown where EtternaOnline has its install button
        let status_text =
            match BeatmapDownloadTracker.status data.id with
            | NotDownloaded -> %"beatmap_browser.row.install"
            | Downloading -> sprintf "%i%%" (int (BeatmapDownloadTracker.progress data.id * 100.0f))
            | Installed -> Icons.CHECK
            | DownloadFailed -> Icons.X

        let status_width = max 40.0f (Text.measure(Style.font, status_text) * 14.0f + 20.0f)

        let status =
            Rect.FromSize(
                bounds.Right - badge_width - keymode_width - status_width - 36.0f,
                bounds.Top + 16.0f,
                status_width,
                26.0f
            )

        Render.rect status Colors.shadow_2.O2
        CardChrome.outline status 1.0f Colors.grey_2.O2

        Text.draw_aligned(
            Style.font,
            status_text,
            14.0f,
            status.CenterX,
            status.Top + 5.0f,
            Colors.grey_1,
            Alignment.CENTER
        )

        Text.draw_aligned(
            Style.font,
            sprintf "%s %s" Icons.PLAY (data.play_count.ToString "N0"),
            13.0f,
            inner.Left,
            inner.Bottom - 22.0f,
            Colors.grey_2,
            Alignment.LEFT
        )
