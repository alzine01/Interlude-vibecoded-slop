namespace Interlude.Features.Import.Osu

open System
open Percyqaz.Common
open Percyqaz.Flux.Graphics
open Percyqaz.Flux.Input
open Percyqaz.Flux.Windowing
open Percyqaz.Flux.UI
open Prelude
open Prelude.Data
open Interlude.UI
open Interlude.Features.Import

module private TextWrap =

    /// Splits text into lines that fit within max_width, at the given font scale.
    /// The engine has no text reflow, so descriptions and comments are laid out manually.
    let lines (scale: float32) (max_width: float32) (text: string) : string list =
        let words = text.Split([| ' '; '\n'; '\r'; '\t' |], StringSplitOptions.RemoveEmptyEntries)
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

/// Lets you paste an osu! oauth client id + secret so comments can be read in-game
type OsuApiSetupPage() =
    inherit Page()

    let client_id = Setting.simple(OsuApi.credentials_value().ClientId)
    let client_secret = Setting.simple(OsuApi.credentials_value().ClientSecret)
    let mutable saved = false

    override this.Content() : Widget =
        let instructions =
            TextWrap.lines 18.0f 900.0f %"beatmap_browser.api.instructions" |> List.truncate 5

        let instruction_widgets : Widget list =
            [
                for i, instruction in List.indexed instructions do
                    let widget : Widget =
                        Text(instruction)
                            .Align(Alignment.LEFT)
                            .Color(Colors.grey_1)
                            .Position(
                                page_position(i, 1, PageWidth.Full)
                                    .ShrinkL(PAGE_LABEL_WIDTH)
                                    .ShrinkY(Style.PADDING)
                            )

                    yield widget
            ]

        let saved_widget : Widget =
            Text(%"beatmap_browser.api.saved")
                .Align(Alignment.LEFT)
                .Color(Colors.green_accent)
                .Position(page_position(13, 1, PageWidth.Full).ShrinkL(PAGE_LABEL_WIDTH))
                .Conditional(fun () -> saved)

        let client_id_widget : Widget = PageTextEntry(%"beatmap_browser.api.client_id", client_id).Pos(7)

        let client_secret_widget : Widget =
            PageTextEntry(%"beatmap_browser.api.client_secret", client_secret).Pos(9)

        let save_widget : Widget =
            PageButton(
                %"beatmap_browser.api.save",
                fun () ->
                    OsuApi.save_credentials (client_id.Value, client_secret.Value)
                    saved <- true
            )
                .Pos(11)

        page_container()
            .With(
                [ client_id_widget; client_secret_widget; save_widget ]
                @ instruction_widgets
                @ [ saved_widget ]
            )

    override this.Title = %"beatmap_browser.api"

type private CommentsState =
    | LoadingComments
    | LoadedComments
    | UnavailableComments

type private BeatmapDetailsView(data: MinoBeatmapSet) =
    inherit NavigationContainer.Base()

    let hero_height = 280.0f

    let beatmaps = data.beatmaps |> Array.filter(fun bm -> bm.mode = "mania")

    let mutable details: OsuBeatmapsetDetails option = None
    let mutable comments_state = LoadingComments
    let mutable comments: OsuComment array = [||]
    let mutable cover: Sprite option = None
    let cover_fade = Animation.Fade(0.0f)
    let mutable download_status = BeatmapDownloadStatus.NotDownloaded
    let mutable download_progress = 0.0f

    let status_text, status_color =
        match data.status with
        | "ranked" -> %"beatmap_browser.status.ranked", Colors.cyan_accent
        | "qualified" -> %"beatmap_browser.status.qualified", Colors.green_accent
        | "loved" -> %"beatmap_browser.status.loved", Colors.pink_accent
        | "pending" -> %"beatmap_browser.status.pending", Colors.grey_1
        | "wip" -> %"beatmap_browser.status.wip", Colors.grey_1
        | _ -> %"beatmap_browser.status.graveyard", Colors.grey_1

    let keymodes_string =
        let modes =
            beatmaps
            |> Seq.map(fun bm -> int bm.cs)
            |> Seq.filter(fun k -> k >= 3 && k <= 10)
            |> Seq.distinct
            |> Seq.sort
            |> Array.ofSeq

        if modes.Length = 0 then ""
        elif modes.Length > 3 then sprintf "%i-%iK" modes.[0] modes.[modes.Length - 1]
        else modes |> Seq.map(sprintf "%iK") |> String.concat ", "

    let download_label () =
        match download_status with
        | BeatmapDownloadStatus.NotDownloaded -> Icons.DOWNLOAD + " " + %"beatmap_browser.details.download"
        | BeatmapDownloadStatus.Downloading ->
            sprintf "%s %i%%" Icons.REFRESH_CW (int (download_progress * 100.0f))
        | BeatmapDownloadStatus.Installed -> Icons.CHECK + " " + %"beatmap_browser.details.installed"
        | BeatmapDownloadStatus.DownloadFailed -> Icons.X + " " + %"beatmap_browser.details.download_failed"

    override this.Navigate() : unit =
        if this.CanPrevious() && (%%"left").Pressed() then
            this.Previous()

        if this.CanNext() && (%%"right").Pressed() then
            this.Next()

        if (%%"select").Pressed() then
            this.SelectFocusedChild()

    member private this.LoadCover() : unit =
        async {
            let! bmp = OsuImages.get_cover data.id

            match bmp with
            | Some bmp ->
                GameThread.defer(fun () ->
                    cover <-
                        Some(
                            Sprite.upload_one
                                false
                                LinearSampling
                                (SpriteUpload.OfImage("OSU_BEATMAP_COVER", bmp))
                        )

                    cover_fade.Target <- 1.0f
                )
            | None -> ()
        }
        |> Async.Start

    /// The cover is a full size texture, so it has to be released when the page closes
    member this.Unload() : unit =
        match cover with
        | Some sprite ->
            Sprite.destroy sprite |> ignore
            cover <- None
        | None -> ()

    member private this.LoadDetails() : unit =
        async {
            let! result = OsuApi.fetch_details data.id

            GameThread.defer(fun () -> details <- result)
        }
        |> Async.Start

    member private this.LoadComments() : unit =
        comments_state <- LoadingComments

        async {
            let! result = OsuApi.fetch_comments data.id

            match result with
            | Some c ->
                GameThread.defer(fun () ->
                    comments <- c
                    comments_state <- LoadedComments
                )
            | None -> GameThread.defer(fun () -> comments_state <- UnavailableComments)
        }
        |> Async.Start

    member private this.Download() : unit =
        if
            download_status = BeatmapDownloadStatus.NotDownloaded
            || download_status = BeatmapDownloadStatus.DownloadFailed
        then
            BeatmapDownload.start
                data
                (fun s -> GameThread.defer(fun () -> download_status <- s))
                (fun p -> GameThread.defer(fun () -> download_progress <- p))

    override this.Init(parent: Widget) : unit =
        this.LoadCover()
        this.LoadDetails()
        this.LoadComments()

        this.Add(
            AngledButton(download_label, (fun () -> this.Download()), (fun () -> Colors.cyan.O3))
                .Position(Position.SliceB(60.0f).SliceL(0.0f, 300.0f)),
            AngledButton(
                %"beatmap_browser.details.open",
                (fun () -> open_url (sprintf "https://osu.ppy.sh/beatmapsets/%i" data.id)),
                (fun () -> Colors.pink.O3)
            )
                .Position(Position.SliceB(60.0f).SliceL(310.0f, 300.0f)),
            AngledButton(
                %"beatmap_browser.details.setup_api",
                (fun () -> OsuApiSetupPage().Show()),
                (fun () -> Colors.grey_2.O3)
            )
                .Position(Position.SliceB(60.0f).SliceR(300.0f))
        )

        base.Init(parent)

    override this.Update(elapsed_ms: float, moved: bool) : unit =
        cover_fade.Update elapsed_ms
        base.Update(elapsed_ms, moved)

    override this.Draw() : unit =
        let bounds = this.Bounds

        Render.rect bounds Colors.shadow_2.O2

        // ------------------------------------------------ banner
        let hero = bounds.SliceT(hero_height)
        Render.rect hero Colors.shadow_1.O3

        match cover with
        | Some sprite -> Render.sprite hero (Color.White.O4a(cover_fade.Alpha)) sprite
        | None -> ()

        // keep the text readable on top of bright cover art
        Render.rect hero (Color.Black.O3)

        let hero_inner = hero.Shrink(40.0f, 0.0f).ShrinkY(26.0f)
        let subtitle_rect = hero_inner.SliceB(28.0f)
        let title_rect = hero_inner.ShrinkB(28.0f).SliceB(62.0f)

        Text.fill(Style.font, data.title, title_rect, Colors.white, Alignment.LEFT)

        Text.fill(
            Style.font,
            sprintf "%s  •  %s" data.artist data.creator,
            subtitle_rect,
            Colors.grey_1,
            Alignment.LEFT
        )

        Render.rect (hero.SliceB(3.0f)) status_color.O3

        let badge = Rect.FromSize(hero.Right - 250.0f, hero.Top + 26.0f, 200.0f, 42.0f)
        Render.rect badge status_color.O2
        Text.fill(Style.font, status_text, badge.Shrink(10.0f, 8.0f), status_color, Alignment.CENTER)

        // ------------------------------------------------ body
        let body =
            bounds.ShrinkT(hero_height).ShrinkB(100.0f).Shrink(40.0f, 26.0f)

        let text_width = body.Width * 0.50f
        let comments_left = body.Left + body.Width * 0.58f
        let comments_width = body.Width * 0.40f

        // left column: stats, difficulties, description
        let mutable y = body.Top
        let mutable room = true

        let line (text: string) (scale: float32) (color: Color) (height: float32) : unit =
            if room && y + height > body.Bottom then
                room <- false

            if room then
                Text.draw_aligned(Style.font, text, scale, body.Left, y, color, Alignment.LEFT)
                y <- y + height

        let header (text: string) : unit =
            y <- y + 10.0f
            line text 18.0f status_color 26.0f
            y <- y + 2.0f

        let bpm, comment_count =
            match details with
            | Some d -> d.Bpm, d.CommentsCount
            | None -> 0.0, 0

        let stats =
            [
                if keymodes_string <> "" then yield keymodes_string
                if bpm > 0.0 then yield sprintf "%.0f BPM" bpm
                yield sprintf "%s %s" Icons.PLAY (data.play_count.ToString("N0"))
                yield sprintf "%s %s" Icons.HEART (data.favourite_count.ToString("N0"))
                yield sprintf "%s %i" Icons.MESSAGE_CIRCLE comment_count
            ]
            |> String.concat "     "

        line stats 18.0f Colors.grey_1 30.0f

        header (%"beatmap_browser.details.difficulties")

        for bm in beatmaps |> Array.truncate 8 do
            line
                (sprintf "%s %.2f     %s" Icons.STAR bm.difficulty_rating bm.version)
                20.0f
                Colors.white
                30.0f

        match details with
        | Some d when d.Description <> "" ->
            header (%"beatmap_browser.details.description")

            for text in TextWrap.lines 17.0f text_width d.Description |> List.truncate 12 do
                line text 17.0f Colors.grey_1 24.0f
        | _ -> ()

        // right column: comments
        let mutable cy = body.Top
        let mutable comments_room = true

        let comment_line (text: string) (scale: float32) (color: Color) (height: float32) : unit =
            if comments_room && cy + height > body.Bottom then
                comments_room <- false

            if comments_room then
                Text.draw_aligned(Style.font, text, scale, comments_left, cy, color, Alignment.LEFT)
                cy <- cy + height

        let comments_header =
            if comment_count > 0 then
                sprintf "%s (%i)" %"beatmap_browser.details.comments" comment_count
            else
                %"beatmap_browser.details.comments"

        comment_line comments_header 18.0f status_color 30.0f
        cy <- cy + 10.0f

        match comments_state with
        | LoadingComments -> comment_line (%"beatmap_browser.details.comments_loading") 17.0f Colors.grey_2 24.0f
        | UnavailableComments ->
            if OsuApi.is_configured() then
                comment_line (%"beatmap_browser.details.comments_unavailable") 17.0f Colors.grey_2 24.0f
            else
                for text in
                    TextWrap.lines 17.0f comments_width %"beatmap_browser.details.comments_need_api"
                    |> List.truncate 6 do
                    comment_line text 17.0f Colors.grey_2 24.0f
        | LoadedComments ->
            if comments.Length = 0 then
                comment_line (%"beatmap_browser.details.no_comments") 17.0f Colors.grey_2 24.0f
            else
                for comment in comments |> Array.truncate 3 do
                    comment_line
                        (sprintf "%s     %s %i" comment.Username Icons.HEART comment.Votes)
                        18.0f
                        Colors.white
                        26.0f

                    for text in
                        TextWrap.lines 17.0f (comments_width - 5.0f) comment.Message |> List.truncate 4 do
                        comment_line text 17.0f Colors.grey_1 23.0f

                    cy <- cy + 12.0f

        base.Draw()

        // ------------------------------------------------ download progress
        if download_status = BeatmapDownloadStatus.Downloading then
            let bar = bounds.SliceB(6.0f)
            Render.rect bar Colors.shadow_2.O3
            Render.rect (bar.SliceL(bar.Width * download_progress)) status_color

type BeatmapDetailsPage(data: MinoBeatmapSet) =
    inherit Page()

    let view = BeatmapDetailsView(data)

    override this.Content() : Widget =
        (view :> Widget).Position(Position.Shrink(60.0f, 40.0f).ShrinkB(50.0f))

    override this.Init(parent: Widget) : unit =
        this.OnClose(fun () -> view.Unload())
        base.Init(parent)

    override this.Title = data.title
