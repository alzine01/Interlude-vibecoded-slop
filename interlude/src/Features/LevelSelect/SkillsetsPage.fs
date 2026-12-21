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
        let bounds = this.Bounds.Shrink(PAGE_MARGIN_X, PAGE_MARGIN_Y).SliceL(PAGE_ITEM_WIDTH)

        // ------------------------------------------------ headline
        Text.fill_b(
            Style.font,
            title,
            bounds.SliceT(40.0f),
            Colors.text,
            Alignment.LEFT
        )

        Text.fill_b(Style.font, artist, bounds.SliceT(70.0f).ShrinkT(40.0f), Colors.text_subheading, Alignment.LEFT)

        let numbers = bounds.SliceT(150.0f).ShrinkT(80.0f)
        let column = numbers.Width / 3.0f

        let msd_text =
            match msd with
            | Some value -> sprintf "MSD %.2f" value
            | None -> "MSD --"

        Text.fill_b(
            Style.font,
            sprintf "%s %.2f" Icons.STAR sr,
            numbers.SliceL(column),
            (Colors.white, Difficulty.color sr),
            Alignment.LEFT
        )

        Text.fill_b(Style.font, msd_text, numbers.SliceL(column * 2.0f).ShrinkL(column), Colors.text, Alignment.CENTER)

        Text.fill_b(
            Style.font,
            dan_label,
            numbers.SliceR(column),
            (dan_accent, Colors.shadow_2),
            Alignment.RIGHT
        )

        // ------------------------------------------------ skillset bars
        let bars = bounds.ShrinkT(160.0f).ShrinkB(60.0f)

        if skills.Length > 0 && bars.Height > 20.0f then
            let row_height = min 46.0f (bars.Height / float32 skills.Length)
            let top = skills |> Array.fold(fun best (_, value) -> max best value) 25.0f

            for i in 0 .. skills.Length - 1 do
                let name, value = skills.[i]
                let row = Rect.FromSize(bars.Left, bars.Top + float32 i * row_height, bars.Width, row_height)
                let label = row.ShrinkY(row_height * 0.25f)

                Text.fill_b(Style.font, name, label.SliceL(200.0f), Colors.text_subheading, Alignment.LEFT)

                let bar = label.ShrinkL(210.0f).ShrinkR(90.0f).ShrinkY(row_height * 0.2f)
                Render.rect bar (Colors.shadow_2.O2)

                Render.rect (bar.SliceL(bar.Width * min 1.0f (value / top))) (Difficulty.color value)

                Text.fill_b(
                    Style.font,
                    sprintf "%.2f" value,
                    label.SliceR(80.0f),
                    (Colors.white, Difficulty.color value),
                    Alignment.RIGHT
                )
        elif note <> "" then
            Text.fill_b(Style.font, note, bars.SliceT(40.0f), Colors.text_greyout, Alignment.LEFT)

        // ------------------------------------------------ footer
        Text.fill_b(Style.font, subtitle, bounds.SliceB(30.0f), Colors.text_greyout, Alignment.LEFT)

        if skills.Length > 0 && note <> "" then
            Text.fill_b(Style.font, note, bounds.SliceB(30.0f), Colors.text_greyout, Alignment.RIGHT)

type SkillsetsPage() =
    inherit Page()

    let display = SkillsetDisplay()

    override this.Content() : Widget =
        // the focusable button is listed first on purpose: a page whose content nothing ever focuses
        // closes itself immediately, which is what stopped this page from opening at all
        NavigationContainer
            .Column()
            .WrapNavigation(false)
            .Position(Position.Shrink(PAGE_MARGIN_X, PAGE_MARGIN_Y))
            .With(
                PageButton(%"menu.back", Menu.Back)
                    .Position(Position.SliceB(AngledButton.HEIGHT).SlicePercentL(0.3f)),
                display.Position(Position.ShrinkB(AngledButton.HEIGHT + Style.PADDING))
            )

    override this.Title = sprintf "%s %s" Icons.LIST (%"levelselect.skillsets")
