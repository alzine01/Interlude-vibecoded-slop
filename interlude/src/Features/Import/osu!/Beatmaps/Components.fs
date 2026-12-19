namespace Interlude.Features.Import.Osu

open System
open Percyqaz.Common
open Percyqaz.Flux.Graphics
open Percyqaz.Flux.Input
open Percyqaz.Flux.UI
open Percyqaz.Flux.Windowing
open Prelude
open Prelude.Data.Imports
open Interlude.Content
open Interlude.UI
open Interlude.Features.Import

type BeatmapDownloadStatus =
    | NotDownloaded
    | Downloading
    | Installed
    | DownloadFailed

module BeatmapDownload =

    /// Downloads, converts and installs a beatmapset, reporting progress and outcome
    let start
        (data: MinoBeatmapSet)
        (set_status: BeatmapDownloadStatus -> unit)
        (set_progress: float32 -> unit)
        : unit =

        set_status Downloading
        set_progress 0.0f

        let task_tracking = TaskTracking.add data.title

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
                progress_callback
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
            | Error reason ->
                Logging.Error "Error importing %s: %s" data.title reason
                Notifications.error(%"notification.install_song_failed", data.title)
                set_status DownloadFailed
        )

/// Star rating -> colour, cool for easy charts and hot for hard ones
module private DifficultyColour =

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

/// Cover art thumbnails for the search results, fetched lazily and released with the page
type BeatmapThumbnails() =

    let sprites = System.Collections.Generic.Dictionary<int, Sprite>()
    let requested = System.Collections.Generic.HashSet<int>()
    let mutable disposed = false

    member this.Get(beatmapset_id: int) : Sprite option =
        match sprites.TryGetValue beatmapset_id with
        | true, sprite -> Some sprite
        | _ ->
            if not disposed && requested.Add beatmapset_id then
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

    member this.Dispose() : unit =
        disposed <- true

        for sprite in sprites.Values do
            Sprite.destroy sprite |> ignore

        sprites.Clear()

type private BeatmapImportCard
    (data: MinoBeatmapSet, activate: unit -> unit, get_thumbnail: int -> Sprite option) =
    inherit
        Container(
            NodeType.Button(fun () ->
                Style.click.Play()
                activate()
            )
        )

    let fill, border, status_text =
        match data.status with
        | "ranked"
        | "approved" -> Colors.cyan, Colors.cyan_accent, %"beatmap_browser.status.ranked"
        | "qualified" -> Colors.green, Colors.green_accent, %"beatmap_browser.status.qualified"
        | "loved" -> Colors.pink, Colors.pink_accent, %"beatmap_browser.status.loved"
        | "pending" -> Colors.grey_2, Colors.grey_1, %"beatmap_browser.status.pending"
        | "wip" -> Colors.grey_2, Colors.grey_1, %"beatmap_browser.status.wip"
        | _ -> Colors.grey_2, Colors.grey_1, %"beatmap_browser.status.graveyard"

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

    static member HEIGHT = 120.0f

    override this.Init(parent: Widget) : unit =
        this.Add(
            Frame(
                Fill = (fun () -> if this.Focused then fill.O3 else fill.O2),
                Border = fun () -> if this.Focused then Colors.white else border.O2
            ),
            MouseListener().Button(this)
        )

        base.Init(parent)

    override this.OnFocus(by_mouse: bool) : unit =
        base.OnFocus(by_mouse)
        Style.hover.Play()

    override this.Draw() : unit =
        base.Draw()

        let inner = this.Bounds.Shrink(Style.PADDING * 2.0f)
        let thumb = inner.SliceL(inner.Height)
        Render.rect thumb Colors.shadow_1.O3

        match get_thumbnail data.id with
        | Some sprite -> Render.sprite thumb Color.White sprite
        | None ->
            Text.fill_b(Style.font, Icons.MUSIC, thumb.Shrink(Style.PADDING * 4.0f), (Colors.grey_2, Colors.shadow_1), Alignment.CENTER)

        let text_area = inner.ShrinkL(inner.Height + Style.PADDING * 3.0f)
        let stats_width = 150.0f
        let body = text_area.ShrinkR(stats_width)

        let line (y: float32) (height: float32) = Rect.FromSize(body.Left, y, body.Width, height)

        Text.fill_b(Style.font, data.title, line inner.Top 32.0f, Colors.text, Alignment.LEFT)

        Text.fill_b(
            Style.font,
            sprintf "%s %s" %"beatmap_browser.card.by" data.artist,
            line (inner.Top + 28.0f) 24.0f,
            Colors.text_subheading,
            Alignment.LEFT
        )

        Text.fill_b(
            Style.font,
            sprintf "%s %s   •   %s" %"beatmap_browser.card.mapped_by" data.creator keymodes_string,
            line (inner.Top + 52.0f) 22.0f,
            (Colors.grey_2, Colors.shadow_1),
            Alignment.LEFT
        )

        let stats_y = inner.Top + 34.0f

        Text.draw_aligned(
            Style.font,
            sprintf "%s %s" Icons.PLAY (data.play_count.ToString("N0")),
            17.0f,
            inner.Right,
            stats_y,
            Colors.grey_1,
            Alignment.RIGHT
        )

        Text.draw_aligned(
            Style.font,
            sprintf "%s %s" Icons.HEART (data.favourite_count.ToString("N0")),
            17.0f,
            inner.Right,
            stats_y + 24.0f,
            Colors.grey_1,
            Alignment.RIGHT
        )

        let pill = Rect.FromSize(inner.Right - 130.0f, inner.Top, 130.0f, 28.0f)
        Render.rect pill border.O2
        Text.fill_b(Style.font, status_text, pill.Shrink(6.0f, 3.0f), (border, Colors.shadow_2), Alignment.CENTER)

        // one little bar per difficulty, coloured by its star rating
        let mutable x = body.Left

        for bm in beatmaps |> Array.truncate 24 do
            Render.rect
                (Rect.FromSize(x, inner.Bottom - 13.0f, 7.0f, 13.0f))
                (DifficultyColour.of_stars bm.difficulty_rating)

            x <- x + 10.0f

        if this.Focused then
            let row_height = 34.0f

            let popover_bounds =
                Rect.FromSize(
                    this.Bounds.Right - 580.0f,
                    this.Bounds.Bottom + Style.PADDING,
                    580.0f,
                    row_height * float32 beatmaps.Length + Style.PADDING * 2.0f
                )

            Render.rect popover_bounds Colors.shadow_2.O3
            let mutable y = popover_bounds.Top + Style.PADDING

            for bm in beatmaps do
                let row = Rect.FromSize(popover_bounds.Left, y, popover_bounds.Width, row_height)

                Render.rect (Rect.FromSize(row.Left + 10.0f, row.Top + 9.0f, 6.0f, 16.0f)) (DifficultyColour.of_stars bm.difficulty_rating)

                Text.fill_b(
                    Style.font,
                    bm.version,
                    row.Translate(22.0f, 0.0f).Shrink(10.0f, 3.0f),
                    Colors.text,
                    Alignment.LEFT
                )

                Text.fill_b(
                    Style.font,
                    sprintf "%s %.2f" Icons.STAR bm.difficulty_rating,
                    row.Shrink(10.0f, 3.0f),
                    Colors.text,
                    Alignment.RIGHT
                )

                y <- y + row_height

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
                AngledButton(label + ":", toggle_dropdown, Colors.cyan.O3)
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
                    Colors.cyan_shadow.O3
                )
                    .LeanRight(false)
                    .Position(Position.ShrinkL(LABEL_AREA_SIZE + AngledButton.LEAN_AMOUNT)),

                dropdown_wrapper
            )
