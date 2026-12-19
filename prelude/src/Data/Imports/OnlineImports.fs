namespace Prelude.Data.Imports

open System
open System.IO
open Percyqaz.Common
open Prelude
open Prelude.Charts
open Prelude.Formats.Conversions
open Prelude.Data
open Prelude.Data.ChartDatabase
open Prelude.Data.Library

module OnlineImports =

    let etterna_download_url (pack_name: string) : Async<Result<string, string>> =
        async {
            let url =
                "https://api.etternaonline.com/api/packs?page=1&limit=1&sort=name&filter[search]="
                + Uri.EscapeDataString(pack_name)

            match! WebServices.download_json_async<_> url with
            | WebResult.Ok(response: {| data: {| download: string |} array |}) ->
                match response.data |> Array.tryExactlyOne with
                | Some d -> return Ok d.download
                | None -> return Error "No matching packs"
            | WebResult.HttpError i -> return Error(sprintf "Http error code %i" i)
            | WebResult.Exception err -> return Error err.Message
        }

    let download_etterna_pack
        (name: string, url: string, library: Library, progress: ProgressCallback, cancellation: ImportCancellation)
        : Async<Result<ConversionResult, string>> =
        async {
            try
                let target =
                    Path.Combine(get_game_folder "Downloads", Guid.NewGuid().ToString() + ".zip")

                if cancellation.IsCancelled then
                    progress Cancelled
                    return Error "Cancelled"
                else

                match!
                    WebServices.download_file_cancellable.RequestAsync(
                        (url, target, Downloading >> progress, fun () -> cancellation.IsCancelled)
                    )
                with
                | false when cancellation.IsCancelled ->
                    progress Cancelled

                    if File.Exists target then
                        FileSystemServices.delete_file.Request(target, ignore)

                    return Error "Cancelled"
                | false ->
                    progress Faulted
                    return Error "Download failure"
                | true when cancellation.IsCancelled ->
                    progress Cancelled
                    FileSystemServices.delete_file.Request(target, ignore)
                    return Error "Cancelled"
                | true ->
                    match! FileSystemImports.convert_stepmania_pack_zip(target, name, library, progress) with
                    | Ok result ->
                        FileSystemServices.delete_file.Request(target, ignore)
                        progress Complete
                        return Ok result
                    | Error reason ->
                        FileSystemServices.delete_file.Request(target, ignore)
                        progress Faulted
                        return Error reason
            with err ->
                Logging.Error "Unexpected exception while downloading '%s': %O" name err
                progress Faulted
                return Error err.Message
        }

    let download_osu_set
        (url: string, library: Library, progress: ProgressCallback, cancellation: ImportCancellation)
        : Async<Result<ConversionResult, string>> =
        async {
            try
                let target =
                    Path.Combine(get_game_folder "Downloads", Guid.NewGuid().ToString() + ".osz")

                if cancellation.IsCancelled then
                    progress Cancelled
                    return Error "Cancelled"
                else

                match!
                    WebServices.download_file_cancellable.RequestAsync(
                        (url, target, Downloading >> progress, fun () -> cancellation.IsCancelled)
                    )
                with
                | false when cancellation.IsCancelled ->
                    progress Cancelled

                    if File.Exists target then
                        FileSystemServices.delete_file.Request(target, ignore)

                    return Error "Cancelled"
                | false ->
                    progress Faulted
                    return Error "Download failure"
                | true when cancellation.IsCancelled ->
                    progress Cancelled
                    FileSystemServices.delete_file.Request(target, ignore)
                    return Error "Cancelled"
                | true ->
                    match! FileSystemImports.auto_detect_import(target, library, progress) with
                    | Ok result ->
                        FileSystemServices.delete_file.Request(target, ignore)
                        progress Complete
                        return Ok result
                    | Error reason ->
                        FileSystemServices.delete_file.Request(target, ignore)
                        progress Faulted
                        return Error reason
            with err ->
                Logging.Error "Unexpected exception while downloading '%s': %O" url err
                progress Faulted
                return Error err.Message
        }

    let download_by_origin
        (origin: ChartOrigin, library: Library, progress: ProgressCallback, cancellation: ImportCancellation)
        =
        async {
            match origin with

            | ChartOrigin.Osu osu ->
                // todo: download via md5 if available
                let url = sprintf "https://catboy.best/d/%in" osu.BeatmapSetId
                return! download_osu_set(url, library, progress, cancellation)

            | ChartOrigin.Quaver _ ->
                progress Faulted
                return Error "No mirror exists for Quaver"

            | ChartOrigin.Etterna(pack: string) ->
                match! etterna_download_url pack with
                | Error reason ->
                    progress Faulted
                    return Error(sprintf "Error getting URL from EtternaOnline for '%s': %s" pack reason)
                | Ok url -> return! download_etterna_pack(pack, url, library, progress, cancellation)
        }

    open Prelude.Backbeat.Archive
    open Prelude.Data.WebServices
    open System.Net.Http

    let private httpclient = new HttpClient()

    // todo: ought to be internal due to its design
    let cdn_install
        (folder: string,
         hash: string,
         chart: Chart,
         song: Song,
         chart_db: ChartDatabase,
         cancellation: ImportCancellation)
        : Async<Result<unit, string>> =
        async {
            let header = Archive.make_chart_header(chart, song)

            try
                if cancellation.IsCancelled then
                    raise ImportCancelled

                let! response = httpclient.GetAsync("https://cdn.yavsrg.net/" + hash) |> Async.AwaitTask

                if cancellation.IsCancelled then
                    raise ImportCancelled

                if not response.IsSuccessStatusCode then
                    return Error "Chart notes not found on server"
                else

                    use! stream = response.Content.ReadAsStreamAsync() |> Async.AwaitTask
                    use br = new BinaryReader(stream)

                    match Chart.ReadFromStreamHeadless(chart.Keys, br) with
                    | Error reason -> return Error(sprintf "Malformed chart: %s" reason)
                    | Ok chart_data ->

                    let actual_hash = chart_data.Hash()

                    if actual_hash <> hash then
                        return Error(sprintf "Hash mismatch: '%s' expected vs '%s' actual" hash actual_hash)
                    else

                    if not(chart_db.AssetStorage.Contains(chart.BackgroundHash)) then

                        let bg_path = Path.Combine(get_game_folder "Downloads", chart.BackgroundHash)

                        let! success =
                            download_file_cancellable.RequestAsync(
                                "https://cdn.yavsrg.net/assets/" + chart.BackgroundHash,
                                bg_path,
                                ignore,
                                fun () -> cancellation.IsCancelled
                            )

                        if cancellation.IsCancelled then
                            raise ImportCancelled

                        if not success then
                            failwithf "Error downloading background '%s'" chart.BackgroundHash

                        let actual_bg_hash = chart_db.AssetStorage.Add(bg_path)

                        if chart.BackgroundHash <> actual_bg_hash then
                            failwithf
                                "Downloaded background hash was '%s', expected '%s'"
                                actual_bg_hash
                                chart.BackgroundHash

                    if not(chart_db.AssetStorage.Contains(chart.AudioHash)) then

                        let audio_path = Path.Combine(get_game_folder "Downloads", chart.AudioHash)

                        let! success =
                            download_file_cancellable.RequestAsync(
                                "https://cdn.yavsrg.net/assets/" + chart.AudioHash,
                                audio_path,
                                ignore,
                                fun () -> cancellation.IsCancelled
                            )

                        if cancellation.IsCancelled then
                            raise ImportCancelled

                        if not success then
                            failwithf "Error downloading audio '%s'" chart.BackgroundHash

                        let actual_audio_hash = chart_db.AssetStorage.Add(audio_path)

                        if chart.AudioHash <> actual_audio_hash then
                            failwithf "Downloaded audio hash was '%s', expected '%s'" actual_audio_hash chart.AudioHash

                    chart_db.Import(
                        [
                            {
                                PackName = folder
                                LoadedFromPath = ""
                                Header = header
                                Chart = chart_data
                            }
                        ]
                    )
                    |> ignore

                    return Ok()
            with
            | ImportCancelled -> return Error "Cancelled"
            | err ->
                // todo: specific exception type for asset errors, handle uncaught exceptions differently
                return Error err.Message
        }
