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

    let hero_height = 250.0f
    let body_scale = 21.0f
    let small_scale = 18.0f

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

    member private this.LoadDetails() : unit =
        async {
            let! result = OsuApi.fetch_details data.id

            match result with
            | Some d ->
                GameThread.defer(fun () -> details <- Some d)

                if d.CoverUrl <> "" then
                    ImageServices.get_cached_image.Request(
                        d.CoverUrl,
                        fun bmp ->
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
                    )
            | None -> ()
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
        this.LoadDetails()
        this.LoadComments()

        this.Add(
            AngledButton(download_label, (fun () -> this.Download()), (fun () -> Colors.cyan.O3))
                .Position(Position.SliceB(70.0f).SliceL(0.0f, 330.0f).Shrink(Style.PADDING)),
            AngledButton(
                %"beatmap_browser.details.open",
                (fun () -> open_url (sprintf "https://osu.ppy.sh/beatmapsets/%i" data.id)),
                (fun () -> Colors.pink.O3)
            )
                .Position(Position.SliceB(70.0f).SliceL(340.0f, 330.0f).Shrink(Style.PADDING)),
            AngledButton(
                %"beatmap_browser.details.setup_api",
                (fun () -> OsuApiSetupPage().Show()),
                (fun () -> Colors.grey_2.O3)
            )
                .Position(Position.SliceB(70.0f).SliceR(330.0f).Shrink(Style.PADDING))
        )

        base.Init(parent)

    override this.Update(elapsed_ms: float, moved: bool) : unit =
        cover_fade.Update elapsed_ms
        base.Update(elapsed_ms, moved)

    override this.Draw() : unit =
        let bounds = this.Bounds

        Render.rect bounds Colors.shadow_2.O2

        // ---- banner ----
        let hero = bounds.SliceT(hero_height)
        Render.rect hero Colors.black.O3

        match cover with
        | Some sprite -> Render.sprite hero (Color.White.O4a(cover_fade.Alpha)) sprite
        | None -> ()

        Render.rect hero (Color.Black.O4a 150)

        let hero_text = hero.Shrink(Style.PADDING * 4.0f, Style.PADDING * 2.0f)

        Text.fill(
            Style.font,
            data.title,
            hero_text.SliceB(75.0f),
            Colors.white,
            Alignment.LEFT
        )

        Text.fill(
            Style.font,
            sprintf "%s  •  %s" data.artist data.creator,
            hero_text.SliceB(45.0f).TranslateY(75.0f),
            Colors.grey_1,
            Alignment.LEFT
        )

        let badge = Rect.FromSize(hero.Right - 250.0f, hero.Top + 25.0f, 190.0f, 45.0f)
        Render.rect badge status_color.O2
        Text.fill(Style.font, status_text, badge.Shrink(Style.PADDING), status_color, Alignment.CENTER)

        // ---- body, laid out by hand since there is no text reflow widget ----
        let body =
            bounds.ShrinkT(hero_height).ShrinkB(80.0f).Shrink(Style.PADDING * 4.0f, Style.PADDING * 2.0f)

        let left = body.Left
        let text_width = body.Width * 0.55f
        let mutable y = body.Top

        let line (text: string) (scale: float32) (color: Color) (height: float32) : unit =
            if y + height <= body.Bottom then
                Text.draw_aligned(Style.font, text, scale, left, y, color, Alignment.LEFT)
                y <- y + height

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

        line stats small_scale Colors.grey_1 34.0f
        y <- y + 8.0f

        line (%"beatmap_browser.details.difficulties") small_scale status_color 32.0f

        for bm in beatmaps |> Array.truncate 6 do
            line (sprintf "%s %.2f    %s" Icons.STAR bm.difficulty_rating bm.version) body_scale Colors.white 30.0f

        y <- y + 16.0f
        line (%"beatmap_browser.details.description") small_scale status_color 32.0f

        match details with
        | Some d when d.Description <> "" ->
            for text in TextWrap.lines small_scale text_width d.Description |> List.truncate 8 do
                line text small_scale Colors.grey_1 25.0f
        | _ -> line (%"beatmap_browser.details.no_description") small_scale Colors.grey_2 25.0f

        // ---- comments, in the right hand column ----
        let comments_left = left + body.Width * 0.6f
        let comments_width = body.Width * 0.4f
        let mutable cy = body.Top

        let comment_line (text: string) (scale: float32) (color: Color) (height: float32) : unit =
            if cy + height <= body.Bottom then
                Text.draw_aligned(Style.font, text, scale, comments_left, cy, color, Alignment.LEFT)
                cy <- cy + height

        comment_line (%"beatmap_browser.details.comments") small_scale status_color 40.0f

        match comments_state with
        | LoadingComments -> comment_line (%"beatmap_browser.details.comments_loading") small_scale Colors.grey_2 25.0f
        | UnavailableComments ->
            if OsuApi.is_configured() then
                comment_line (%"beatmap_browser.details.comments_unavailable") small_scale Colors.grey_2 25.0f
            else
                for text in
                    TextWrap.lines small_scale comments_width %"beatmap_browser.details.comments_need_api"
                    |> List.truncate 6 do
                    comment_line text small_scale Colors.grey_2 25.0f
        | LoadedComments ->
            if comments.Length = 0 then
                comment_line (%"beatmap_browser.details.no_comments") small_scale Colors.grey_2 25.0f
            else
                for comment in comments |> Array.truncate 4 do
                    comment_line
                        (sprintf "%s    %s %i" comment.Username Icons.HEART comment.Votes)
                        small_scale
                        Colors.white
                        26.0f

                    for text in
                        TextWrap.lines small_scale (comments_width - 10.0f) comment.Message
                        |> List.truncate 4 do
                        comment_line text small_scale Colors.grey_1 23.0f

                    cy <- cy + 10.0f

        base.Draw()

        // ---- download progress ----
        if download_status = BeatmapDownloadStatus.Downloading then
            let bar = bounds.SliceB(6.0f)
            Render.rect bar Colors.shadow_2.O3
            Render.rect (bar.SliceL(bar.Width * download_progress)) status_color

type BeatmapDetailsPage(data: MinoBeatmapSet) =
    inherit Page()

    override this.Content() : Widget =
        (BeatmapDetailsView(data) :> Widget).Position(Position.Shrink(60.0f, 40.0f).ShrinkB(50.0f))

    override this.Title = data.title
