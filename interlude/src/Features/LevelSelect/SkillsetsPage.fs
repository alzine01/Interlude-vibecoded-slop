namespace Interlude.Features.LevelSelect

open System
open System.Threading
open Percyqaz.Common
open Percyqaz.Flux.Graphics
open Percyqaz.Flux.UI
open Percyqaz.Flux.Windowing
open Prelude
open Prelude.Charts
open Prelude.Calculator
open Prelude.Calculator.Dan
open Prelude.Mods
open Interlude.UI
open Interlude.Features.Gameplay

/// The skillset breakdown of the selected chart, laid out like Etterna's: one bar per skillset,
/// sorted from the chart's strongest to its weakest, with the three headline numbers an Etterna
/// player would compare - the chart's own star rating, its MinaCalc MSD and the dan it belongs to.
type private SkillsetDisplay() =
    inherit Container(NodeType.None)

    let names =
        [| "Stream"; "Jumpstream"; "Handstream"; "Stamina"; "Jackspeed"; "Chordjack"; "Technical" |]

    let mutable generation = 0

    let mutable sr = 0.0f
    let mutable msd: float32 option = None
    let mutable skills: (string * float32) array = [||]
    let mutable dan_label = "--"
    let mutable dan_accent = Colors.white
    let mutable subtitle = ""
    let mutable note = ""
    let mutable title = ""
    let mutable artist = ""

    let refresh (info: LoadedChartInfo) : unit =
        generation <- generation + 1
        let this_generation = generation

        let rate = SelectedChart.rate.Value
        let mods_for_msd = Map.remove "mirror" SelectedChart.selected_mods.Value
        let note_data = (ModState.apply mods_for_msd info.Chart).ToNoteData()

        sr <- info.Difficulty.Overall
        title <- info.ChartMeta.DifficultyName
        artist <- info.ChartMeta.Artist
        subtitle <- sprintf "%iK  ·  %s  ·  %.2fx" note_data.Keys info.NotecountsString (float rate)
        msd <- None
        skills <- [||]
        note <- ""
        dan_label <- "--"
        dan_accent <- Colors.white

        let bpm =
            match TimeArray.first info.Chart.BPM with
            | Some first -> float (MS_PER_MINUTE / first.Data.MsPerBeat)
            | None -> 0.0

        let od =
            info.ChartMeta.Origins
            |> Seq.tryPick (function
                | ChartOrigin.Osu o -> Some(float o.SourceOD)
                | _ -> None)
            |> Option.defaultValue Adapter.DEFAULT_OD

        let keys_supported = note_data.Keys = 4 || note_data.Keys = 6 || note_data.Keys = 7

        async {
            let scores = if keys_supported then MinaCalcRating.calculate rate note_data 0.93 else None

            let fallback =
                if keys_supported then None else MinaCalcRating.calculate_overall_msd_fallback rate note_data

            let dan =
                try
                    DanCalc.analyze(rate, note_data, bpm, od)
                with err ->
                    Logging.Debug "Couldn't estimate a dan for the skillset page: %O" err
                    None

            GameThread.defer (fun () ->
                if this_generation = generation then
                    match scores with
                    | Some scores ->
                        msd <- Some scores.Overall

                        skills <-
                            [|
                                names.[0], scores.Stream
                                names.[1], scores.Jumpstream
                                names.[2], scores.Handstream
                                names.[3], scores.Stamina
                                names.[4], scores.Jackspeed
                                names.[5], scores.Chordjack
                                names.[6], scores.Technical
                            |]
                            |> Array.sortByDescending snd
                    | None ->
                        msd <- fallback

                        note <-
                            if keys_supported then
                                "MinaCalc bridge not found - only the DanCalc MSD is available"
                            else
                                sprintf "%iK charts have no MinaCalc skillsets (4K, 6K and 7K only)" note_data.Keys

                    match dan with
                    | Some dan ->
                        dan_label <- Format.format dan
                        dan_accent <- dan.Accent
                    | None -> dan_label <- "--"
            )
        }
        |> Async.Start

    override this.Init(parent: Widget) : unit =
        SelectedChart.on_chart_update_or_change_finished.Add refresh
        SelectedChart.if_loaded refresh
        base.Init(parent)

    override this.Draw() : unit =
        // the page sits on top of the level select, so it brings its own surface
        Render.rect this.Bounds (Colors.shadow_2.O4a 205)

        let panel = this.Bounds.Shrink(PAGE_MARGIN_X - 30.0f, PAGE_MARGIN_Y - 40.0f)
        Render.rect (panel.Expand(2.0f)) (Colors.white.O1)
        Render.rect panel (Colors.shadow_1.O4a 235)
        Render.rect (panel.SliceT(3.0f)) (Difficulty.color sr)

        let content = panel.Shrink(34.0f, 26.0f).ShrinkB(74.0f)
        let left = content.Left
        let width = content.Width
        let top = content.Top

        let row (y: float32) (height: float32) : Rect = Rect.FromSize(left, top + y, width, height)

        // ------------------------------------------------ chart name and details
        Text.fill_b(Style.font, title, (row 0.0f 54.0f).SlicePercentL(0.62f), Colors.text, Alignment.LEFT)

        Text.fill_b(
            Style.font,
            subtitle,
            row 0.0f 54.0f,
            Colors.text_greyout,
            Alignment.RIGHT
        )

        Text.fill_b(
            Style.font,
            artist,
            row 54.0f 30.0f,
            Colors.text_subheading,
            Alignment.LEFT
        )

        Render.rect (row 96.0f 2.0f) (Colors.white.O1)

        // ------------------------------------------------ the three headline numbers
        let column_width = width / 3.0f
        let headline = 118.0f

        let number (index: int) (value: string) (caption: string) (value_color: System.Drawing.Color) (background: System.Drawing.Color) : unit =
            let column = Rect.FromSize(left + float32 index * column_width, top + headline, column_width, 84.0f)
            Text.fill_b(Style.font, value, column, (value_color, background), Alignment.CENTER)

            Text.fill_b(
                Style.font,
                caption,
                Rect.FromSize(column.Left, top + headline + 88.0f, column_width, 22.0f),
                Colors.text_greyout,
                Alignment.CENTER
            )

        number
            0
            (sprintf "%s %.2f" Icons.STAR sr)
            (%"levelselect.skillsets.star")
            Colors.white
            (Difficulty.color sr)

        let msd_text =
            match msd with
            | Some value -> sprintf "%.2f" value
            | None -> "--"

        number 1 msd_text (%"levelselect.skillsets.msd") Colors.white (Colors.shadow_2)

        number 2 dan_label (%"levelselect.skillsets.dan") dan_accent Colors.shadow_2

        Render.rect (row (headline + 118.0f) 2.0f) (Colors.white.O1)

        // ------------------------------------------------ skillset bars
        let bars_top = top + headline + 134.0f
        let bars_bottom = content.Bottom - 44.0f
        let bars_height = bars_bottom - bars_top

        if skills.Length > 0 && bars_height > 40.0f then
            let row_height = min 64.0f (bars_height / float32 skills.Length)
            let strongest = skills |> Array.fold(fun best (_, value) -> max best value) 25.0f
            let label_height = min 34.0f (row_height * 0.72f)
            let bar_height = min 22.0f (row_height * 0.36f)

            for i in 0 .. skills.Length - 1 do
                let name, value = skills.[i]
                let row_top = bars_top + float32 i * row_height
                let text_y = row_top + row_height * 0.5f - label_height * 0.5f

                Text.fill_b(
                    Style.font,
                    name,
                    Rect.FromSize(left, text_y, 250.0f, label_height),
                    Colors.text_subheading,
                    Alignment.LEFT
                )

                let track =
                    Rect.FromSize(
                        left + 260.0f,
                        row_top + row_height * 0.5f - bar_height * 0.5f,
                        max 120.0f (width - 400.0f),
                        bar_height
                    )

                Render.rect track (Colors.white.O1)

                let filled = track.SliceL(track.Width * min 1.0f (value / strongest))
                Render.rect filled (Difficulty.color value)

                Text.fill_b(
                    Style.font,
                    sprintf "%.2f" value,
                    Rect.FromSize(track.Right + 16.0f, text_y, 120.0f, label_height),
                    (Colors.white, Difficulty.color value),
                    Alignment.RIGHT
                )
        elif note <> "" then
            Text.fill_b(
                Style.font,
                note,
                Rect.FromSize(left, bars_top, width, 34.0f),
                Colors.text_greyout,
                Alignment.LEFT
            )

        // ------------------------------------------------ text at the bottom
        Text.fill_b(
            Style.font,
            note,
            Rect.FromSize(left, content.Bottom - 32.0f, width, 30.0f),
            Colors.text_greyout,
            Alignment.RIGHT
        )

/// Your own skillset ratings - the same aggregation Etterna's profile shows, from every score you
/// have on file, rather than one chart's skillsets.
type private PlayerSkillsetDisplay() =
    inherit Container(NodeType.None)

    let names = PlayerRating.SKILLSETS

    override this.Init(parent: Widget) : unit =
        PlayerRating.recalculate ()
        base.Init(parent)

    override this.Draw() : unit =
        Render.rect this.Bounds (Colors.shadow_2.O4a 205)

        let panel = this.Bounds.Shrink(PAGE_MARGIN_X - 30.0f, PAGE_MARGIN_Y - 40.0f)
        let state = PlayerRating.current ()
        let overall = state |> Option.map (fun s -> s.Overall) |> Option.defaultValue 0.0f

        Render.rect (panel.Expand(2.0f)) (Colors.white.O1)
        Render.rect panel (Colors.shadow_1.O4a 235)
        Render.rect (panel.SliceT(3.0f)) (Difficulty.color overall)

        let content = panel.Shrink(34.0f, 26.0f).ShrinkB(74.0f)
        let left = content.Left
        let width = content.Width
        let top = content.Top

        let row (y: float32) (height: float32) : Rect = Rect.FromSize(left, top + y, width, height)

        // ------------------------------------------------ what this is, and how far along it is
        Text.fill_b(
            Style.font,
            %"levelselect.skillsets.player_title",
            (row 0.0f 54.0f).SlicePercentL(0.62f),
            Colors.text,
            Alignment.LEFT
        )

        let subtitle =
            match state with
            | Some s when s.Complete ->
                sprintf "%i %s  ·  %i %s" s.Charts (%"levelselect.skillsets.charts") s.Scores (%"levelselect.skillsets.scores")
            | Some s -> sprintf "%s %i/%i" (%"levelselect.skillsets.calculating") s.Done s.Total
            | None -> %"levelselect.skillsets.calculating"

        Text.fill_b(Style.font, subtitle, row 0.0f 54.0f, Colors.text_greyout, Alignment.RIGHT)

        Render.rect (row 96.0f 2.0f) (Colors.white.O1)

        // ------------------------------------------------ the headline number
        let column_width = width / 3.0f
        let headline = 118.0f

        let number (index: int) (value: string) (caption: string) (value_color: System.Drawing.Color) (background: System.Drawing.Color) : unit =
            let column = Rect.FromSize(left + float32 index * column_width, top + headline, column_width, 84.0f)
            Text.fill_b(Style.font, value, column, (value_color, background), Alignment.CENTER)

            Text.fill_b(
                Style.font,
                caption,
                Rect.FromSize(column.Left, top + headline + 88.0f, column_width, 22.0f),
                Colors.text_greyout,
                Alignment.CENTER
            )

        number 0 (sprintf "%.2f" overall) (%"levelselect.skillsets.overall") Colors.white (Difficulty.color overall)

        let count (select: PlayerRating.State -> int) : string =
            match state with
            | Some s -> string (select s)
            | None -> "--"

        number 1 (count (fun s -> s.Charts)) (%"levelselect.skillsets.charts") Colors.white Colors.shadow_2
        number 2 (count (fun s -> s.Scores)) (%"levelselect.skillsets.scores") Colors.white Colors.shadow_2

        Render.rect (row (headline + 118.0f) 2.0f) (Colors.white.O1)

        // ------------------------------------------------ skillset bars
        let bars_top = top + headline + 134.0f
        let bars_bottom = content.Bottom - 44.0f
        let bars_height = bars_bottom - bars_top

        match state with
        | Some s when s.Scores > 0 && bars_height > 40.0f ->
            let skills = Array.zip names s.Skillsets |> Array.sortByDescending snd
            let row_height = min 64.0f (bars_height / float32 skills.Length)
            let strongest = skills |> Array.fold(fun best (_, value) -> max best value) 25.0f
            let label_height = min 34.0f (row_height * 0.72f)
            let bar_height = min 22.0f (row_height * 0.36f)

            for i in 0 .. skills.Length - 1 do
                let name, value = skills.[i]
                let row_top = bars_top + float32 i * row_height
                let text_y = row_top + row_height * 0.5f - label_height * 0.5f

                Text.fill_b(
                    Style.font,
                    name,
                    Rect.FromSize(left, text_y, 250.0f, label_height),
                    Colors.text_subheading,
                    Alignment.LEFT
                )

                let track =
                    Rect.FromSize(
                        left + 260.0f,
                        row_top + row_height * 0.5f - bar_height * 0.5f,
                        max 120.0f (width - 400.0f),
                        bar_height
                    )

                Render.rect track (Colors.white.O1)

                let filled = track.SliceL(track.Width * min 1.0f (value / strongest))
                Render.rect filled (Difficulty.color value)

                Text.fill_b(
                    Style.font,
                    sprintf "%.2f" value,
                    Rect.FromSize(track.Right + 16.0f, text_y, 120.0f, label_height),
                    (Colors.white, Difficulty.color value),
                    Alignment.RIGHT
                )
        | _ ->
            let message =
                match state with
                | Some s when s.Complete -> %"levelselect.skillsets.no_scores"
                | Some _ -> %"levelselect.skillsets.calculating"
                | None -> %"levelselect.skillsets.calculating"

            Text.fill_b(
                Style.font,
                message,
                Rect.FromSize(left, bars_top, width, 34.0f),
                Colors.text_greyout,
                Alignment.LEFT
            )

        // ------------------------------------------------ text at the bottom
        match state with
        | Some s when s.NoBridge && s.Scores = 0 ->
            Text.fill_b(
                Style.font,
                %"levelselect.skillsets.no_bridge",
                Rect.FromSize(left, content.Bottom - 32.0f, width, 30.0f),
                Colors.text_greyout,
                Alignment.RIGHT
            )
        | _ -> ()

type SkillsetsPage() =
    inherit Page()

    static let selected_tab = Setting.simple 1

    let tab_container = SwapContainer()
    let chart_display = SkillsetDisplay()
    let player_display = PlayerSkillsetDisplay()

    let tab_options: (Widget * string) array =
        [|
            chart_display, %"levelselect.skillsets.chart"
            player_display, %"levelselect.skillsets.player"
        |]

    override this.Header() : Widget =
        TabButtons
            .CreatePersistent(tab_options, tab_container, selected_tab)
            .Position(Position.SlicePercentL(0.4f).ShrinkT(50.0f).SliceT(TabButtons.HEIGHT).ShrinkX(40.0f))

    override this.Content() : Widget =
        // an invisible focusable element is listed first on purpose: a page whose content nothing
        // ever focuses closes itself immediately, which is what stopped this page from opening at all.
        // Going back is the page's own footer button, which draws on top of the display.
        NavigationContainer
            .Column()
            .WrapNavigation(false)
            .Position(Position.DEFAULT)
            .With(
                Dummy(NodeType.Leaf).Position(Position.DEFAULT),
                tab_container.Position(Position.DEFAULT)
            )


    override this.Title = Icons.LIST + %"levelselect.skillsets"
