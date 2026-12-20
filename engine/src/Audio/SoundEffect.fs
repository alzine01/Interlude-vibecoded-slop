namespace Percyqaz.Flux.Audio

open System
open ManagedBass
open Percyqaz.Common

/// The level of each kind of sample, applied on top of the master volume
module SoundEffectLevel =

    /// Menu clicks, hovers and notifications
    let mutable ui: float = 1.0
    /// Gameplay sounds, previews and anything that isn't part of the interface
    let mutable effects: float = 1.0

type SoundEffect =
    private
        {
            mutable ID: int
            mutable ChannelID: int
            /// Kept so a sample that bass releases after it finishes can be loaded again
            Data: byte array
            /// Interface sounds follow the UI volume, everything else follows the effects volume
            IsUi: bool
        }

    static member Default =
        {
            ID = 0
            ChannelID = 0
            Data = Array.empty
            IsUi = false
        }

    static member FromStream(source: string, stream: IO.Stream) : SoundEffect =
        SoundEffect.FromStream(source, stream, false)

    static member FromStream(source: string, stream: IO.Stream, is_ui: bool) : SoundEffect =
        use ms = new IO.MemoryStream()
        stream.CopyTo(ms)
        let data = ms.ToArray()

        let id =
            Bass.SampleLoad(data, 0L, data.Length, 1, BassFlags.SampleOverrideLongestPlaying ||| BassFlags.Prescan)

        if id = 0 then
            Logging.Error "Couldn't load sound effect '%s': %O" source Bass.LastError

        let channel = Bass.SampleGetChannel(id)
        { ID = id; ChannelID = channel; Data = data; IsUi = is_ui }

    /// The volume this kind of sample is played at, not including the master volume
    member this.Level : float =
        if this.IsUi then SoundEffectLevel.ui else SoundEffectLevel.effects

    member this.Free() : unit =
        if this.ID <> 0 then
            Bass.SampleFree(this.ID).LogBassError()

    member this.ChangeDevice() : unit =
        Bass.ChannelSetDevice(this.ID, Bass.CurrentDevice).LogBassError()
        this.ChannelID <- Bass.SampleGetChannel(this.ID)

    /// Bass hands the channel back when playback finishes, so it's (re)acquired before every play.
    /// If the sample itself was released it's loaded again from the data it was created from.
    member private this.AcquireChannel() : int =
        let mutable channel = Bass.SampleGetChannel(this.ID)

        if channel = 0 && this.Data.Length > 0 then
            Bass.SampleFree(this.ID).LogBassError()

            this.ID <-
                Bass.SampleLoad(
                    this.Data,
                    0L,
                    this.Data.Length,
                    1,
                    BassFlags.SampleOverrideLongestPlaying ||| BassFlags.Prescan
                )

            channel <- Bass.SampleGetChannel(this.ID)

        if channel <> 0 then
            this.ChannelID <- channel

        channel

    member this.Play(volume: float) : unit =
        if this.ID <> 0 then
            let channel = this.AcquireChannel()

            if channel <> 0 then
                Bass
                    .ChannelSetAttribute(channel, ChannelAttribute.Volume, volume * 2.0 * this.Level)
                    .LogBassError()

                Bass.ChannelPlay(channel, true).LogBassError()

    member this.Play() : unit = this.Play(1.0)

    member this.Stop() : unit =
        if this.ID <> 0 then
            Bass.ChannelStop(this.ChannelID).LogBassError()

    /// Whether the sound is still coming out of the speakers - used to know when a one-shot has finished
    member this.IsPlaying : bool =
        this.ID <> 0
        && (match Bass.ChannelIsActive this.ChannelID with
            | PlaybackState.Playing
            | PlaybackState.Stalled -> true
            | _ -> false)
