namespace Interlude.Features.Play

open System
open System.IO
open Percyqaz.Common
open Percyqaz.Flux.Audio
open Percyqaz.Flux.UI
open Prelude
open Interlude.Options
open Interlude.UI

/// The sounds the assists make. They are synthesised so the game doesn't have to ship any files, and
/// so a tick can be as short as 12ms without a loading time.
module AssistSound =

    let private SAMPLE_RATE = 44100.0
    let private SAMPLE_RATE_INT = 44100

    /// Stops a held-down note from turning into a burst of clicks
    let private MAX_SOUNDS_PER_FRAME = 8

    // ---------------------------------------------------------------- sound design

    let private length_of (milliseconds: float) : int =
        max 1 (int (SAMPLE_RATE * milliseconds / 1000.0))

    /// A tone that slides in pitch and decays, with an optional burst of noise on the front of it.
    /// A still sine wave with a hard start is what made the first version sound like a test tone.
    let private tone
        (seed: int)
        (start_freq: float)
        (end_freq: float)
        (length_ms: float)
        (decay_ms: float)
        (attack_ms: float)
        (noise_amount: float)
        (noise_decay_ms: float)
        : float32 array =
        let length = length_of length_ms
        let samples = Array.zeroCreate<float32> length
        let rng = Random(seed)
        let mutable phase = 0.0

        for i = 0 to length - 1 do
            let t = float i / SAMPLE_RATE * 1000.0
            let progress = float i / float length

            let freq = start_freq + (end_freq - start_freq) * progress
            phase <- phase + 2.0 * Math.PI * freq / SAMPLE_RATE

            let body = sin phase * exp (-t / decay_ms)
            let transient = (rng.NextDouble() * 2.0 - 1.0) * noise_amount * exp (-t / noise_decay_ms)
            let attack = if attack_ms <= 0.0 then 1.0 else min 1.0 (t / attack_ms)

            samples.[i] <- float32 ((body + transient) * attack)

        samples

    /// Three quick bursts of smoothed noise - what a clap actually is, rather than one long hiss
    let private clap (seed: int) (length_ms: float) : float32 array =
        let length = length_of length_ms
        let samples = Array.zeroCreate<float32> length
        let rng = Random(seed)
        let mutable smoothed = 0.0

        for i = 0 to length - 1 do
            let t = float i / SAMPLE_RATE * 1000.0
            let mutable envelope = 0.0

            for burst = 0 to 2 do
                let start = float burst * 9.0

                if t >= start then
                    let quieter = 1.0 - float burst * 0.25
                    envelope <- max envelope (exp (-(t - start) / 7.0) * quieter)

            // averaging consecutive samples takes the hiss out and leaves a body behind
            smoothed <- smoothed * 0.6 + (rng.NextDouble() * 2.0 - 1.0) * 0.4
            samples.[i] <- float32 (smoothed * envelope * 1.7)

        samples

    /// Scales so the loudest sample hits the given level, which keeps the assists from being deafening
    let private normalise (peak: float32) (samples: float32 array) : float32 array =
        let loudest = samples |> Array.fold (fun best s -> max best (abs s)) 0.0f

        if loudest <= 0.0f then
            samples
        else
            samples |> Array.map (fun s -> s * peak / loudest)

    /// 16-bit mono PCM - the smallest thing BASS will always read back
    let private wav (samples: float32 array) : byte array =
        use stream = new MemoryStream()
        use writer = new BinaryWriter(stream)

        writer.Write("RIFF"B)
        writer.Write(36 + samples.Length * 2)
        writer.Write("WAVE"B)
        writer.Write("fmt "B)
        writer.Write(16)
        writer.Write(1s) // PCM
        writer.Write(1s) // mono
        writer.Write(SAMPLE_RATE_INT)
        writer.Write(SAMPLE_RATE_INT * 2) // bytes per second
        writer.Write(2s) // bytes per frame
        writer.Write(16s) // bits per sample
        writer.Write("data"B)
        writer.Write(samples.Length * 2)

        for s in samples do
            writer.Write(int16 (Math.Clamp(s, -1.0f, 1.0f) * 32767.0f))

        writer.Flush()
        stream.ToArray()

    let private render (kind: string) (style: string) : float32 array =
        match kind, style with
        // hitting a note - a short wooden knock rather than a beep, because this one plays thousands
        // of times in a chart
        | "tick", "wood" -> tone 11 950.0 620.0 30.0 9.0 0.4 0.25 2.0 |> normalise 0.55f
        | "tick", "beep" -> tone 12 1250.0 1150.0 42.0 18.0 1.5 0.0 1.0 |> normalise 0.5f
        | "tick", _ -> tone 13 2100.0 1500.0 24.0 7.0 0.3 0.35 1.5 |> normalise 0.55f
        // clap - on every note's time, so it's the rhythm aid rather than feedback
        | "clap", "snap" -> tone 21 3200.0 2100.0 22.0 6.0 0.2 0.5 1.2 |> normalise 0.5f
        | "clap", "tone" -> tone 22 1350.0 1250.0 34.0 12.0 1.0 0.1 1.0 |> normalise 0.5f
        | "clap", _ -> clap 23 55.0 |> normalise 0.55f
        // metronome - has to stay audible under a whole chart
        | "metronome", "wood" -> tone 31 1100.0 780.0 40.0 13.0 0.5 0.2 2.0 |> normalise 0.55f
        | "metronome", "beep" -> tone 32 830.0 800.0 55.0 26.0 2.5 0.0 1.0 |> normalise 0.5f
        | "metronome", _ -> tone 33 1650.0 1400.0 30.0 9.0 0.4 0.25 1.5 |> normalise 0.55f
        | _ -> tone 99 1400.0 1200.0 30.0 10.0 0.5 0.2 2.0 |> normalise 0.5f

    // ---------------------------------------------------------------- caching + playback

    let private loaded = System.Collections.Generic.Dictionary<string, SoundEffect>()

    /// Etterna's own assist sound, which it uses for both the clap and the metronome. Shipped with
    /// the game and loaded from the assembly so choosing 'Etterna' sounds exactly the same here.
    let private etterna_effect =
        lazy
            (try
                use stream = Interlude.Resources.EmbeddedResource.GetStream "Sounds.EtternaAssistClap.ogg"
                let effect = SoundEffect.FromStream("Etterna assist clap", stream)
                Interlude.Content.Sounds.add "assist.etterna" effect
                Some effect
             with err ->
                 Logging.Error "Couldn't load Etterna's assist sound: %O" err
                 None)

    let private sound (kind: string) (style: string) : SoundEffect option =
        let key = kind + "/" + style

        if style = "etterna" then
            etterna_effect.Value
        else
            match loaded.TryGetValue key with
            | true, effect -> Some effect
            | _ ->
                try
                    let effect = SoundEffect.FromStream(key, new MemoryStream(wav (render kind style)))
                    loaded.[key] <- effect
                    Some effect
                with err ->
                    Logging.Error "Couldn't make the '%s' assist sound: %O" key err
                    None

    /// Builds every sound up front so the first note of a chart doesn't hitch
    let preload () : unit =
        etterna_effect.Value |> ignore

        for kind in [ "tick"; "clap"; "metronome" ] do
            for style in [ "click"; "click2"; "wood"; "beep"; "clap"; "clap2"; "snap"; "tone" ] do
                sound kind style |> ignore

    let play (kind: string) (style: string) (volume: float) : unit =
        if volume > 0.0 then
            match sound kind style with
            | Some effect -> effect.Play(volume)
            | None -> ()

    let max_per_frame = MAX_SOUNDS_PER_FRAME

    /// The choices offered in the assists page
    let tick_styles: (string * string) array =
        [| "click", "Click"; "wood", "Wood"; "beep", "Beep" |]

    let clap_styles: (string * string) array =
        [| "etterna", "Etterna"; "clap2", "Clap"; "snap", "Snap"; "tone", "Tone" |]

    let metronome_styles: (string * string) array =
        [| "etterna", "Etterna"; "click2", "Click"; "wood", "Wood"; "beep", "Beep" |]

/// Plays the enabled assists along with a chart. Times are in chart units, which is what
/// `Song.Time` counts in, so notes and beats can be compared to it directly.
type Assists(chart: Charts.Chart) =

    let note_times: Time array = chart.Notes |> Array.map(fun note -> note.Time)

    /// Every beat of the chart, and whether it starts the measure (those are played a little louder)
    let beat_data: (Time * bool) array =
        if chart.BPM.Length = 0 then
            [||]
        else
            let beats = ResizeArray<Time * bool>()

            let end_time =
                (TimeArray.last chart.Notes |> Option.map(fun note -> note.Time))
                |> Option.defaultValue chart.BPM.[chart.BPM.Length - 1].Time
                |> fun last -> last + 5000.0f<ms>

            for i in 0 .. chart.BPM.Length - 1 do
                let segment = chart.BPM.[i]
                let step = segment.Data.MsPerBeat * 1.0f<beat>
                let meter = max 1 (int (float segment.Data.Meter))
                let next_segment = if i + 1 < chart.BPM.Length then chart.BPM.[i + 1].Time else end_time

                let mutable t = segment.Time
                let mutable beat = 0

                while t < next_segment && t < end_time && beats.Count < 400000 do
                    beats.Add((t, beat % meter = 0))
                    t <- t + step
                    beat <- beat + 1

            Array.ofSeq beats

    let beat_times: Time array = beat_data |> Array.map fst
    let beat_accents: bool array = beat_data |> Array.map snd

    let mutable note_cursor = 0
    let mutable beat_cursor = 0
    let mutable last_time = -Time.infinity

    /// The assists are effects, so the effects volume slider in the options is the only volume knob
    /// they have - this is just the base level they sit at within that
    let LEVEL = 0.5

    /// Jumps the cursors to a time without playing everything in between
    let seek (time: Time) : unit =
        let mutable i = 0
        while i < note_times.Length && note_times.[i] < time do
            i <- i + 1
        note_cursor <- i

        let mutable b = 0
        while b < beat_times.Length && beat_times.[b] < time do
            b <- b + 1
        beat_cursor <- b

        last_time <- time

    do
        AssistSound.preload ()
        seek 0.0f<ms>

    /// Call once a frame with the current chart time, and how much chart time the frame will cover.
    /// Sounds due inside that window are played now, so on average they leave the speakers on the
    /// beat rather than up to a frame after it.
    member this.Update(chart_time: Time, lookahead: Time) : unit =
        // a pause, a retry or a seek would otherwise dump every missed sound at once
        if chart_time < last_time - 500.0f<ms> || chart_time - last_time > 1000.0f<ms> then
            seek chart_time
        else
            let horizon = chart_time + min lookahead 40.0f<ms>
            let level = LEVEL
            let played = ref 0

            // plays one sound per due entry, giving up on the rest of the frame so a burst of notes
            // can't turn into a wall of clicks
            let advance (times: Time array) (cursor: int ref) (on_due: int -> unit) : unit =
                let mutable due = cursor.Value < times.Length && times.[cursor.Value] <= horizon

                while due && played.Value < AssistSound.max_per_frame do
                    on_due cursor.Value
                    played.Value <- played.Value + 1
                    cursor.Value <- cursor.Value + 1
                    due <- cursor.Value < times.Length && times.[cursor.Value] <= horizon

            // moves a cursor along without playing, for an assist that's switched off
            let skip (times: Time array) (cursor: int ref) : unit =
                while cursor.Value < times.Length && times.[cursor.Value] <= horizon do
                    cursor.Value <- cursor.Value + 1

            let note_position = ref note_cursor
            let beat_position = ref beat_cursor

            if options.AssistClaps.Value then
                let style = options.AssistClapSound.Value
                advance note_times note_position (fun _ -> AssistSound.play "clap" style level)
            else
                skip note_times note_position

            if options.AssistMetronome.Value then
                let style = options.AssistMetronomeSound.Value

                advance
                    beat_times
                    beat_position
                    (fun i ->
                        AssistSound.play "metronome" style (if beat_accents.[i] then level * 1.4 else level)
                    )
            else
                skip beat_times beat_position

            note_cursor <- note_position.Value
            beat_cursor <- beat_position.Value
            last_time <- chart_time

    /// Call when a note is hit
    member this.NoteHit() : unit =
        if options.AssistTick.Value then
            AssistSound.play "tick" options.AssistTickSound.Value LEVEL

/// The toggles and sound choices for the assists, opened from the mods menu like pacemaker
type AssistsOptionsPage() =
    inherit Page()

    override this.Content() : Widget =
        page_container()
            .With(
                PageSetting(%"gameplay.assists.tick", Checkbox options.AssistTick)
                    .Help(Help.Info("gameplay.assists.tick"))
                    .Pos(0),
                PageSetting(
                    %"gameplay.assists.tick_sound",
                    SelectDropdown(AssistSound.tick_styles, options.AssistTickSound)
                )
                    .Pos(2),
                PageSetting(%"gameplay.assists.claps", Checkbox options.AssistClaps)
                    .Help(Help.Info("gameplay.assists.claps"))
                    .Pos(5),
                PageSetting(
                    %"gameplay.assists.clap_sound",
                    SelectDropdown(AssistSound.clap_styles, options.AssistClapSound)
                )
                    .Pos(7),
                PageSetting(%"gameplay.assists.metronome", Checkbox options.AssistMetronome)
                    .Help(Help.Info("gameplay.assists.metronome"))
                    .Pos(10),
                PageSetting(
                    %"gameplay.assists.metronome_sound",
                    SelectDropdown(AssistSound.metronome_styles, options.AssistMetronomeSound)
                )
                    .Pos(12)
            )

    override this.Title = sprintf "%s %s" Icons.ACTIVITY (%"gameplay.assists")
