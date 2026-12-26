namespace Interlude.Features.OptionsMenu.Gameplay

open Percyqaz.Common
open Percyqaz.Flux.UI
open Prelude
open Interlude.Options
open Interlude.UI
open Interlude.Features.Pacemaker
open Interlude.Features.Skins

type private TallPageContent(height: float32, node_type: NodeType) =
    inherit Container(node_type)

    interface IHeight with
        member this.Height = height

    static member Create(end_row: int, child: Widget) : TallPageContent =
        let h = float32 end_row * 0.5f * PAGE_ITEM_HEIGHT
        TallPageContent(h, NodeType.Container(K(Some child))).With(child)

type GameplayPage() =
    inherit Page()

    static member ScrollSpeed() : PageSetting =
        PageSetting(%"gameplay.scrollspeed", Slider.Percent(Setting.uom options.ScrollSpeed))
            .With(
                Text(fun () ->
                    [
                        ((1080.0f - options.HitPosition.Value) / float32 options.ScrollSpeed.Value).ToString("F0")
                        (float32 options.ScrollSpeed.Value * 12.698412f).ToString("F1")
                        (float32 options.ScrollSpeed.Value * 33.9f / 2.38f).ToString("F1")
                        "C"
                        + (60000.0f * float32 options.ScrollSpeed.Value
                           / Interlude.Content.Content.NoteskinConfig.DefaultColumnWidth)
                            .ToString("F0")
                    ]
                    %> "gameplay.scrollspeed.info"
                )
                    .Align(Alignment.CENTER)
                    .Position(page_position(2, 1, PageWidth.Normal).ShrinkL(PAGE_LABEL_WIDTH))
            )
            .Help(Help.Info("gameplay.scrollspeed"))

    static member HitPosition() : PageSetting =
        PageSetting(%"gameplay.hitposition", Slider(options.HitPosition, Step = 1f))
            .Help(Help.Info("gameplay.hitposition"))

    static member Upscroll() : PageSetting =
        PageSetting(%"gameplay.upscroll", Checkbox options.Upscroll).Help(Help.Info("gameplay.upscroll"))

    static member BackgroundDim() : PageSetting =
        PageSetting(%"gameplay.backgrounddim", Slider.Percent(options.BackgroundDim))
            .Help(Help.Info("gameplay.backgrounddim"))

    static member DarkMode() : PageSetting =
        PageSetting(
            %"system.darkmode",
            Checkbox(options.DarkMode |> Setting.trigger(fun dark -> Palette.dark_mode <- dark))
        )
            .Help(Help.Info("system.darkmode"))

    static member HoldToGiveUp() : PageSetting =
        PageSetting(%"gameplay.hold_to_give_up", Checkbox options.HoldToGiveUp)
            .Help(Help.Info("gameplay.hold_to_give_up"))

    static member HideHitNotes() : PageSetting =
        PageSetting(%"gameplay.hide_hit_notes", Checkbox options.VanishingNotes)
            .Help(Help.Info("gameplay.hide_hit_notes"))

    static member OnQuitOut() : PageSetting =
        PageSetting(
            %"gameplay.on_quit_out",
            SelectDropdown(
                [|
                    QuitOutBehaviour.SaveAndShow, %"gameplay.on_quit_out.save_and_show"
                    QuitOutBehaviour.Show, %"gameplay.on_quit_out.show"
                    QuitOutBehaviour.Ignore, %"gameplay.on_quit_out.ignore"
                |],
                options.QuitOutBehaviour
            )
        )

    static member Lanecover() : PageButton =
        PageButton(%"gameplay.lanecover", fun () -> LanecoverPage().Show()).Help(Help.Info("gameplay.lanecover"))

    static member Pacemaker() : PageButton =
        PageButton(%"gameplay.pacemaker", fun () -> PacemakerOptionsPage().Show()).Help(Help.Info("gameplay.pacemaker"))

    static member Keybinds() : PageButton =
        PageButton(%"gameplay.keybinds", fun () -> GameplayBindsPage().Show()).Help(Help.Info("gameplay.keybinds"))

    static member DanCalcEnabled() : PageSetting =
        PageSetting(%"gameplay.dancalc.enabled", Checkbox options.DanCalcEnabled)
            .Help(Help.Info("gameplay.dancalc.enabled"))

    static member DanEngine() : PageSetting =
        PageSetting(
            %"gameplay.dancalc.engine",
            SelectDropdown(
                [|
                    "interlude", %"gameplay.dancalc.engine.interlude"
                    "danoverlay", %"gameplay.dancalc.engine.danoverlay"
                |],
                options.DanEngine
                |> Setting.trigger (fun engine -> Prelude.Calculator.Dan.DanCalc.set_engine (engine = "danoverlay"))
            )
        )
            .Help(Help.Info("gameplay.dancalc.engine"))

    static member DanCalcDebug() : PageSetting =
        PageSetting(%"gameplay.dancalc.debug", Checkbox options.DanCalcDebug)
            .Help(Help.Info("gameplay.dancalc.debug"))

    static member DanCalibrate() : PageButton =
        PageButton(%"gameplay.dancalc.calibration", fun () -> Interlude.Features.LevelSelect.DanCalibration.start ())
            .Help(Help.Info("gameplay.dancalc.calibration"))

    override this.Content() : Widget =
        let preview = new SkinPreview(SkinPreview.RIGHT_HAND_SIDE(0.35f).TranslateY(200.0f))
        this.DisposeOnDestroy(preview)

        let settings =
            NavigationContainer
                .Column()
                .WrapNavigation(false)
                .With(
                    GameplayPage.ScrollSpeed().Pos(0),
                    GameplayPage.HitPosition().Pos(3),
                    GameplayPage.Upscroll().Pos(5),
                    GameplayPage.BackgroundDim().Pos(7),
                    GameplayPage.DarkMode().Pos(9),
                    GameplayPage.HoldToGiveUp().Pos(11),
                    GameplayPage.HideHitNotes().Pos(13),
                    GameplayPage.OnQuitOut().Pos(15),
                    GameplayPage.Lanecover().Pos(18),
                    GameplayPage.Pacemaker().Pos(20),
                    GameplayPage.Keybinds().Pos(23),
                    GameplayPage.DanCalcEnabled().Pos(26),
                    GameplayPage.DanEngine().Pos(28).Conditional(options.DanCalcEnabled.Get),
                    GameplayPage.DanCalcDebug().Pos(30).Conditional(options.DanCalcEnabled.Get),
                    GameplayPage.DanCalibrate().Pos(32).Conditional(options.DanCalcEnabled.Get)
                )

        let scroll =
            TallPageContent.Create(34, settings)
            |> ScrollContainer
            |> _.Position(Position.Shrink(PAGE_MARGIN_X, PAGE_MARGIN_Y).SliceL(PAGE_ITEM_WIDTH))

        Container(NodeType.None).With(scroll, preview) :> Widget

    override this.Title = %"gameplay"
