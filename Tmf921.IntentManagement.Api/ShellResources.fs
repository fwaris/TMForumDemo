namespace Tmf921.IntentManagement.Api

open System
open System.Collections.Concurrent
open System.Diagnostics
open System.IO
open System.Text.Json
open System.Text.Json.Nodes
open System.Text.Json.Serialization

type ShellStore() =
    let hubs = ConcurrentDictionary<string, JsonObject>()
    let intentSpecifications = ConcurrentDictionary<string, JsonObject>()
    let intentReports = ConcurrentDictionary<string, JsonObject>()
    let processingRecords = ConcurrentDictionary<string, IntentProcessingRecord>()

    member _.Hubs = hubs
    member _.IntentSpecifications = intentSpecifications
    member _.IntentReports = intentReports
    member _.ProcessingRecords = processingRecords

type ShellProcessResult =
    { ExitCode: int
      Stdout: string
      Stderr: string }

type ShellProcessStartError =
    { FileName: string
      Arguments: string
      WorkingDirectory: string
      Message: string }

[<AutoOpen>]
module ShellJson =
    let nowText () = DateTimeOffset.UtcNow.ToString("O")

    let private isRepoRootCandidate path =
        File.Exists(Path.Combine(path, "TMForumDemo.fst.config.json"))
        || File.Exists(Path.Combine(path, "Tmf921IntentManagementShell.slnx"))

    let private tryFindRepoRoot startPath =
        let rec loop path =
            if String.IsNullOrWhiteSpace path then
                None
            elif isRepoRootCandidate path then
                Some path
            else
                let parent = Directory.GetParent(path)
                if isNull parent then None else loop parent.FullName

        if String.IsNullOrWhiteSpace startPath then
            None
        else
            let fullPath = Path.GetFullPath startPath
            let startDir =
                if Directory.Exists fullPath then
                    fullPath
                else
                    Path.GetDirectoryName fullPath

            loop startDir

    let repoRoot () =
        let configuredRoot = Environment.GetEnvironmentVariable("TMF921_REPO_ROOT")

        if String.IsNullOrWhiteSpace configuredRoot then
            tryFindRepoRoot AppContext.BaseDirectory
            |> Option.orElseWith (fun () -> tryFindRepoRoot (Directory.GetCurrentDirectory()))
            |> Option.defaultValue (Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..")))
        else
            Path.GetFullPath configuredRoot

    let configureBaseSerializerOptions (options: JsonSerializerOptions) =
        options.DefaultIgnoreCondition <- JsonIgnoreCondition.WhenWritingNull
        options.PropertyNameCaseInsensitive <- true
        options.TypeInfoResolver <- JsonSerializerOptions.Default.TypeInfoResolver
        options

    let configureSerializerOptions (options: JsonSerializerOptions) =
        configureBaseSerializerOptions options |> ignore

        options.Converters.Add(
            JsonFSharpConverter(
                JsonFSharpOptions
                    .Default()
                    .WithSkippableOptionFields(SkippableOptionFields.FromJsonSerializerOptions, true)
                    .WithAllowNullFields(true)
            )
        )

        options

    let llmStructuredOutputSerializerOptions =
        JsonSerializerOptions() |> configureBaseSerializerOptions

    let cloneNode (element: JsonElement) : JsonNode =
        JsonNode.Parse(element.GetRawText())

    let ensureObject (element: JsonElement) =
        match cloneNode element with
        | :? JsonObject as o -> o
        | _ -> JsonObject()

    let href (basePath: string) (id: string) = $"{basePath}/{id}"

    let serializerOptions =
        JsonSerializerOptions() |> configureSerializerOptions

    let private wantedWithRequiredMetadata (obj: JsonObject) (wanted: Set<string>) =
        [ "@type"; "id"; "href" ]
        |> List.fold (fun (acc: Set<string>) name -> if obj.ContainsKey(name) then acc.Add(name) else acc) wanted

    let selectFields (fields: string) (value: 'a) : JsonNode =
        let node = JsonSerializer.SerializeToNode(value, serializerOptions)
        if String.IsNullOrWhiteSpace(fields) then
            node
        else
            let wanted =
                fields.Split(',', StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
                |> Set.ofArray

            match node with
            | :? JsonObject as obj ->
                let wanted = wantedWithRequiredMetadata obj wanted
                let result = JsonObject()
                for name in wanted do
                    match obj[name] with
                    | null -> ()
                    | v -> result[name] <- v.DeepClone()
                result :> JsonNode
            | :? JsonArray as arr ->
                let filtered = JsonArray()
                for item in arr do
                    match item with
                    | :? JsonObject as obj ->
                        let wanted = wantedWithRequiredMetadata obj wanted
                        let result = JsonObject()
                        for name in wanted do
                            match obj[name] with
                            | null -> ()
                            | v -> result[name] <- v.DeepClone()
                        filtered.Add(result)
                    | _ -> filtered.Add(item)
                filtered :> JsonNode
            | _ -> node

module ShellTools =
    let private trimToOption (value: string) =
        if String.IsNullOrWhiteSpace value then None else Some(value.Trim())

    let private getEnvironmentVariable name =
        Environment.GetEnvironmentVariable(name) |> trimToOption

    let private containsPathSeparator (value: string) =
        value.Contains(Path.DirectorySeparatorChar)
        || value.Contains(Path.AltDirectorySeparatorChar)
        || value.Contains("/")
        || value.Contains("\\")

    let private isPathLike (value: string) =
        Path.IsPathRooted value || containsPathSeparator value

    let private fullToolPath (value: string) =
        let expanded = Environment.ExpandEnvironmentVariables(value.Trim())
        if Path.IsPathRooted expanded then
            Path.GetFullPath expanded
        else
            Path.GetFullPath(Path.Combine(repoRoot (), expanded))

    let private tryExistingPathCandidate candidate =
        candidate
        |> Option.bind (fun value ->
            if isPathLike value then
                let fullPath = fullToolPath value
                if File.Exists fullPath then Some fullPath else None
            else
                None)

    let private tryReadToolConfigString (propertyName: string) =
        let configPath = Path.Combine(repoRoot (), "TMForumDemo.fst.config.json")

        if File.Exists configPath then
            try
                use stream = File.OpenRead configPath
                use document = JsonDocument.Parse stream
                let mutable property = Unchecked.defaultof<JsonElement>

                if document.RootElement.TryGetProperty(propertyName, &property)
                   && property.ValueKind = JsonValueKind.String then
                    property.GetString() |> Option.ofObj |> Option.bind trimToOption
                else
                    None
            with _ ->
                None
        else
            None

    let private tryReadFStarConfigExecutable () =
        tryReadToolConfigString "fstar_exe"

    let private tryReadZ3ConfigExecutable () =
        tryReadToolConfigString "z3_exe"

    let fstarExecutable () =
        let configuredExecutable = tryReadFStarConfigExecutable ()

        match getEnvironmentVariable "TMF921_FSTAR_EXE" |> Option.orElseWith (fun () -> getEnvironmentVariable "FSTAR_EXE") with
        | Some value when isPathLike value -> fullToolPath value
        | Some value -> value
        | None ->
            [ configuredExecutable
              Some ".tools/fstar/bin/fstar.exe"
              Some "tools/fstar/bin/fstar.exe" ]
            |> List.tryPick tryExistingPathCandidate
            |> Option.orElseWith (fun () ->
                configuredExecutable
                |> Option.bind (fun value -> if isPathLike value then None else Some value))
            |> Option.defaultValue "fstar.exe"

    let z3Executable () =
        let configuredExecutable = tryReadZ3ConfigExecutable ()

        match getEnvironmentVariable "TMF921_Z3_EXE" |> Option.orElseWith (fun () -> getEnvironmentVariable "Z3_EXE") with
        | Some value when isPathLike value -> Some(fullToolPath value)
        | Some value -> Some value
        | None ->
            [ configuredExecutable
              Some ".tools/z3/bin/z3.exe"
              Some "tools/z3/bin/z3.exe" ]
            |> List.tryPick tryExistingPathCandidate
            |> Option.orElseWith (fun () ->
                configuredExecutable
                |> Option.bind (fun value -> if isPathLike value then None else Some value))

    let fstarSmtArguments () =
        z3Executable ()
        |> Option.map (fun executable -> $"--smt \"{executable}\"")
        |> Option.defaultValue ""

    let runProcess fileName arguments =
        let info = ProcessStartInfo()
        info.FileName <- fileName
        info.Arguments <- arguments
        info.RedirectStandardOutput <- true
        info.RedirectStandardError <- true
        info.UseShellExecute <- false

        try
            use proc = new Process()
            proc.StartInfo <- info
            proc.Start() |> ignore

            let stdout = proc.StandardOutput.ReadToEnd()
            let stderr = proc.StandardError.ReadToEnd()
            proc.WaitForExit()

            Ok
                { ExitCode = proc.ExitCode
                  Stdout = stdout
                  Stderr = stderr }
        with ex ->
            Error
                { FileName = fileName
                  Arguments = arguments
                  WorkingDirectory = Directory.GetCurrentDirectory()
                  Message = ex.Message }
