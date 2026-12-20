namespace Interlude.UI

open Percyqaz.Flux.Audio
open Interlude.Options

/// Pushes the volume settings into the audio engine.
/// Master scales everything, then music / effects / interface each have their own level on top of it
module Sound =

    let apply_volumes () : unit =
        Audio.set_levels
            options.AudioVolume.Value
            options.MusicVolume.Value
            options.EffectVolume.Value
            options.UiVolume.Value

        // alt-tabbing ducks to this level
        Audio.set_unfocused_scale options.UnfocusedVolume.Value
