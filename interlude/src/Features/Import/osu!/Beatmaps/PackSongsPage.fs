namespace Interlude.Features.Import.Osu

open Percyqaz.Flux.Graphics
open Percyqaz.Flux.UI
open Prelude
open Interlude.UI
open Interlude.Features.Import

/// The cover art banner at the top of a pack page, like the one on a song's page on EtternaOnline
type private PackBanner(data: MinoBeatmapSet, get_art: int -> Sprite option, stat_line: string, chips: string) =
    inherit StaticWidget(NodeType.None)

    override this.Draw() : unit =
        let bounds = this.Bounds
        let inner = bounds.Shrink(28.0f, 20.0f)

        Render.rect bounds (!*(Palette.DARK.O1))

        match get_art data.id with
        | Some sprite -> Render.sprite bounds Color.White sprite
        | None -> ()

        let bands = 8
        let band_height = bounds.Height / float32 bands

        for i in 0 .. bands - 1 do
            Render.rect
                (Rect.FromSize(bounds.Left, bounds.Bottom - band_height * float32 (i + 1), bounds.Width, band_height + 1.0f))
                (Palette.shadow (max 0 (185 - 18 * i)))

        Render.rect (bounds.SliceB(3.0f)) !*(Palette.ACCENT)

        Text.draw_aligned(
            Style.font,
            TextWrap.truncate 32.0f (inner.Width - 240.0f) data.title,
            32.0f,
            inner.Left,
            inner.Top,
            Colors.white,
            Alignment.LEFT
        )

        Text.draw_aligned(
            Style.font,
            TextWrap.truncate 17.0f (inner.Width - 240.0f) (sprintf "%s %s" %"beatmap_browser.card.by" data.artist),
            17.0f,
            inner.Left,
            inner.Top + 42.0f,
            Colors.grey_1,
            Alignment.LEFT
        )

        Text.draw_aligned(Style.font, stat_line, 14.0f, inner.Left, inner.Top + 68.0f, Colors.grey_2, Alignment.LEFT)

        if chips <> "" then
            Text.draw_aligned(
                Style.font,
                TextWrap.truncate 14.0f (inner.Width - 240.0f) chips,
                14.0f,
                inner.Left,
                inner.Top + 90.0f,
                Colors.cyan_accent,
                Alignment.LEFT
            )

/// The stats of a beatmapset: its ranked status, keymodes and star range
type private PackStatsPanel(data: MinoBeatmapSet, beatmaps: MinoBeatmap array) =
    inherit StaticWidget(NodeType.None)

    let status_text, status_colour =
        match data.status with
        | "ranked"
        | "approved" -> %"beatmap_browser.status.ranked", Colors.cyan_accent
        | "qualified" -> %"beatmap_browser.status.qualified", Colors.green_accent
        | "loved" -> %"beatmap_browser.status.loved", Colors.pink_accent
        | "pending" -> %"beatmap_browser.status.pending", Colors.grey_1
        | "wip" -> %"beatmap_browser.status.wip", Colors.grey_1
        | _ -> %"beatmap_browser.status.graveyard", Colors.grey_1

    let star_range =
        if beatmaps.Length = 0 then
            ""
        else
            sprintf "%.2f - %.2f" (beatmaps |> Array.map _.difficulty_rating |> Array.min) beatmaps.[beatmaps.Length - 1].difficulty_rating

    override this.Draw() : unit =
        let bounds = this.Bounds
        let inner = bounds.Shrink(18.0f, 16.0f)

        Render.rect bounds (!*(Palette.MAIN.O2))
        Render.rect (bounds.SliceT(3.0f)) !*(Palette.ACCENT)

        let mutable y = inner.Top

        let row (label: string) (value: string) (colour: Color) (height: float32) =
            Text.draw_aligned(Style.font, label, 15.0f, inner.Left, y, Colors.grey_2, Alignment.LEFT)
            Text.draw_aligned(Style.font, value, 15.0f, inner.Right, y, colour, Alignment.RIGHT)
            y <- y + height

        row %"beatmap_browser.pack.status" status_text status_colour 30.0f
        row %"beatmap_browser.pack.charts" (string beatmaps.Length) Colors.grey_1 30.0f
        row %"beatmap_browser.pack.stars" star_range Colors.grey_1 34.0f
        row %"beatmap_browser.sort.play_count" (data.play_count.ToString "N0") Colors.grey_1 30.0f
        row %"beatmap_browser.pack.favourites" (data.favourite_count.ToString "N0") Colors.grey_1 30.0f

        if beatmaps.Length > 0 then
            y <- y + 8.0f
            Text.draw_aligned(Style.font, %"beatmap_browser.pack.keys", 15.0f, inner.Left, y, Colors.grey_2, Alignment.LEFT)
            y <- y + 26.0f

            let keymodes =
                beatmaps
                |> Array.map(fun bm -> int bm.cs)
                |> Array.countBy id
                |> Array.sortBy fst

            for keymode, count in keymodes do
                Text.draw_aligned(Style.font, sprintf "%iK" keymode, 14.0f, inner.Left, y, Colors.grey_1, Alignment.LEFT)

                Text.draw_aligned(
                    Style.font,
                    string count,
                    14.0f,
                    inner.Right,
                    y,
                    Colors.grey_1,
                    Alignment.RIGHT
                )

                y <- y + 24.0f

        Text.draw_aligned(
            Style.font,
            TextWrap.truncate 13.0f inner.Width (sprintf "%s %s" %"beatmap_browser.card.mapped_by" data.creator),
            13.0f,
            inner.Left,
            inner.Bottom - 22.0f,
            Colors.grey_2,
            Alignment.LEFT
        )

/// The difficulties of one beatmapset, laid out like the songs inside an Etterna pack
type BeatmapPackSongsPage(data: MinoBeatmapSet) =
    inherit Page()

    let thumbnails = BeatmapThumbnails()

    let beatmaps =
        data.beatmaps
        |> Array.filter(fun bm -> bm.mode = "mania" && bm.cs >= 3.0 && bm.cs <= 10.0)
        |> Array.sortBy(fun bm -> bm.difficulty_rating)

    let keymodes_string =
        let modes =
            beatmaps |> Array.map(fun bm -> int bm.cs) |> Array.distinct |> Array.sort

        if modes.Length = 0 then ""
        elif modes.Length > 3 then sprintf "%iK-%iK" modes.[0] modes.[modes.Length - 1]
        else modes |> Array.map(sprintf "%iK") |> String.concat ", "

    let rows =
        FlowContainer.Vertical<BeatmapDifficultyRow>(BeatmapDifficultyRow.HEIGHT, Spacing = Style.PADDING * 2.0f)

    let scroll_container = ScrollContainer(rows, Margin = Style.PADDING)

    override this.Focusable = rows.Focusable

    override this.Content() : Widget =
        let banner =
            PackBanner(
                data,
                thumbnails.GetCard,
                sprintf "%s %.2f   •   %s %s" Icons.STAR (if beatmaps.Length = 0 then 0.0 else beatmaps.[beatmaps.Length - 1].difficulty_rating) Icons.PLAY (data.play_count.ToString "N0"),
                keymodes_string
            )

        for beatmap in beatmaps do
            rows.Add(
                BeatmapDifficultyRow(
                    data,
                    beatmap,
                    (fun () -> BeatmapDetailsPage(data).Show()),
                    thumbnails.GetCard
                )
            )

        NavigationContainer
            .Column()
            .With(
                BeatmapPackDownloadButton(data)
                    .Position(Position.SliceT(180.0f).SliceR(180.0f).Shrink(24.0f, 24.0f)),
                banner.Position(Position.SliceT(180.0f)),
                PackStatsPanel(data, beatmaps)
                    .Position(Position.ShrinkT(200.0f).ShrinkB(20.0f).SliceR(320.0f)),
                NavigationContainer
                    .Column()
                    .Position(Position.ShrinkT(200.0f).ShrinkR(340.0f).ShrinkB(20.0f))
                    .With(
                        Dummy(NodeType.Leaf),
                        scroll_container,
                        EmptyState(Icons.MUSIC, %"beatmap_browser.pack.empty")
                            .Position(Position.ShrinkT(120.0f))
                            .Conditional(fun () -> beatmaps.Length = 0)
                    )
            )

    override this.Init(parent: Widget) : unit =
        this.OnClose(fun () -> thumbnails.Dispose())
        base.Init(parent)

    override this.Title = data.title
