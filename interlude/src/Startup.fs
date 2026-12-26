namespace Interlude.UI

open Percyqaz.Common
open Percyqaz.Flux.Audio
open Percyqaz.Flux.UI
open Percyqaz.Flux.Windowing
open System
open System.IO
open Prelude
open Prelude.Calculator.Dan
open Interlude.Options
open Interlude.Content
open Interlude.Features.Gameplay
open Interlude.Features.MainMenu
open Interlude.Features.Mounts
open Interlude.Features.LevelSelect
open Interlude.Features.Multiplayer
open Interlude.Features.Printerlude
open Interlude.Features.Import
open Interlude.Features.Toolbar
open Interlude.Features.Online
open Interlude.Features.Stats
open Interlude.Features.Skins

module Startup =

    let mutable private deinit_required = false
    let mutable private deinit_once = false

    let init (instance: int) : Screen.ScreenRoot =
        Options.init ()
        Palette.dark_mode <- options.DarkMode.Value

        Logging.Info
            "Dark mode: %b (from %s)"
            Palette.dark_mode
            (Path.Combine(get_game_folder "Data", "options.json"))

        Content.Init ()
        let msd_path = Path.Combine(AppContext.BaseDirectory, "DanCalc", "msd.exe")
        Msd.configure msd_path

        // the dan engine is a stored choice, so it has to be in place before anything is rated
        DanCalc.set_engine (options.DanEngine.Value = "danoverlay")

        // Every MSD in the game - the level select, the Skillsets page, the score screen and the dan
        // calculator - comes from the MinaCalc bridge when it is present. The bundled msd.exe is an
        // older MinaCalc that has to be told nothing, so it only serves as the fallback.
        Msd.set_provider (
            Some(fun rate chart ->
                MinaCalcRating.calculate rate chart 0.93
                |> Option.map (fun scores ->
                    ({
                        Overall = float scores.Overall
                        Stream = float scores.Stream
                        Jumpstream = float scores.Jumpstream
                        Handstream = float scores.Handstream
                        Stamina = float scores.Stamina
                        Jackspeed = float scores.Jackspeed
                        Chordjack = float scores.Chordjack
                        Technical = float scores.Technical
                     }
                     : MsdScores)))
        )

        match Msd.is_available () with
        | true -> Logging.Info "MSD ready (bundled msd.exe fallback: %b)" (File.Exists msd_path)
        | false -> Logging.Warn "MSD unavailable (%s)" (Msd.last_failure ())

        let post_init_thunk () =
            Content.LoadData()
            Printerlude.init instance
            StatsSync.init()
            SelectedChart.init()
            Mounts.init()
            Network.init()
            DiscordRPC.init()
            Interlude.Updates.check_for_updates()
            WindowThread.on_file_drop.Add(FileDrop.handle_many)
            deinit_required <- true

        Screen.init
            [|
                LoadingScreen(post_init_thunk)
                MainMenuScreen()
                LobbyScreen()
                LevelSelectScreen()
            |]

        Sound.apply_volumes ()
        Song.DownRatesChangePitch <- options.AudioPitchRatesDown.Value
        Song.UpRatesChangePitch <- options.AudioPitchRatesUp.Value

        Gameplay.watch_replay <- LevelSelect.watch_replay
        Gameplay.continue_endless_mode <- LevelSelect.continue_endless_mode
        Gameplay.retry <- fun () -> SelectedChart.if_loaded LevelSelect.play

        SkinHotReload.init SelectSkinsPage EditNoteskin.EditNoteskinPage

        Screen.ScreenRoot(Toolbar())

    type ShutdownType =
        | Normal
        | InternalCrash
        | ExternalCrash

    let deinit (shutdown_type: ShutdownType) (show_crash_splash: unit -> unit) : unit =
        if deinit_once then
            ()
        else
            deinit_once <- true

            if deinit_required then
                Content.Deinit()
                Options.deinit()
                Network.deinit()
                Printerlude.deinit()
                DiscordRPC.deinit()

            match shutdown_type with
            | Normal -> Logging.Info("Thank you for playing")
            | InternalCrash ->
                show_crash_splash()
                Logging.Shutdown()
                Option.iter open_directory Logging.LogFile
            | ExternalCrash ->
                show_crash_splash()
                Logging.Critical("The game was abnormally force-quit, but was able to shut down correctly")
                Logging.Shutdown()
