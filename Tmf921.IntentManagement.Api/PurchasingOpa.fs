namespace Tmf921.IntentManagement.Api

open System
open System.Diagnostics
open System.IO
open System.Text.Json

[<RequireQualifiedAccess>]
module private PurchasingOpaRuntime =
    let private nonEmpty (value: string) =
        if String.IsNullOrWhiteSpace value then None else Some(value.Trim())

    let executable () =
        [ Environment.GetEnvironmentVariable("OPA_EXE") |> nonEmpty
          Environment.GetEnvironmentVariable("PURCHASING_OPA_EXE") |> nonEmpty
          let localName = if OperatingSystem.IsWindows() then "opa.exe" else "opa"
          let localPath = Path.Combine(repoRoot (), ".tools", "opa", localName)
          if File.Exists localPath then Some localPath else None ]
        |> List.choose id
        |> List.tryHead
        |> Option.defaultValue (if OperatingSystem.IsWindows() then "opa.exe" else "opa")

    let policyDirectory () =
        Path.Combine(repoRoot (), "Tmf921.IntentManagement.Api", "PurchasingPolicies")

    let private quoteArgument (value: string) =
        "\"" + value.Replace("\"", "\\\"") + "\""

    let evaluate (input: PurchasingPolicyInput) =
        let inputPath = Path.Combine(Path.GetTempPath(), $"purchasing-opa-{Guid.NewGuid():N}.json")

        try
            try
                File.WriteAllText(inputPath, JsonSerializer.Serialize(input, serializerOptions))

                let startInfo = ProcessStartInfo()
                startInfo.FileName <- executable ()
                startInfo.Arguments <-
                    String.concat
                        " "
                        [ "eval"
                          "--format=json"
                          "--bundle"
                          quoteArgument (policyDirectory ())
                          "--input"
                          quoteArgument inputPath
                          "data.purchasing.result" ]
                startInfo.RedirectStandardOutput <- true
                startInfo.RedirectStandardError <- true
                startInfo.UseShellExecute <- false
                startInfo.CreateNoWindow <- true

                use opaProcess = new Process()
                opaProcess.StartInfo <- startInfo
                opaProcess.Start() |> ignore
                let stdout = opaProcess.StandardOutput.ReadToEnd()
                let stderr = opaProcess.StandardError.ReadToEnd()
                opaProcess.WaitForExit()

                if opaProcess.ExitCode = 0 then
                    Ok stdout
                else
                    Error(if String.IsNullOrWhiteSpace stderr then stdout else stderr)
            with ex ->
                Error ex.Message
        finally
            try
                if File.Exists inputPath then File.Delete inputPath
            with _ ->
                ()

    let parseResult (json: string) =
        try
            use document = JsonDocument.Parse(json)
            let root = document.RootElement
            let results = root.GetProperty("result")

            if results.ValueKind <> JsonValueKind.Array || results.GetArrayLength() = 0 then
                Error "OPA returned no purchasing result."
            else
                let expressions = results[0].GetProperty("expressions")

                if expressions.ValueKind <> JsonValueKind.Array || expressions.GetArrayLength() = 0 then
                    Error "OPA returned no purchasing expression value."
                else
                    let value = expressions[0].GetProperty("value")
                    let allow = value.GetProperty("allow").GetBoolean()
                    let mutable violationsElement = Unchecked.defaultof<JsonElement>

                    let issues =
                        if value.TryGetProperty("violations", &violationsElement) then
                            violationsElement.EnumerateArray()
                            |> Seq.map (fun violation ->
                                let code = violation.GetProperty("code").GetString()
                                let message = violation.GetProperty("message").GetString()
                                $"{code}: {message}")
                            |> Seq.toList
                        else
                            []

                    Ok(allow, issues)
        with ex ->
            let excerpt = if json.Length <= 1200 then json else json.Substring(0, 1200) + "…"
            Error $"{ex.Message} OPA output: {excerpt}"

type OpaPurchasingPolicyEvaluator() =
    interface IPurchasingPolicyEvaluator with
        member _.Evaluate input =
            match PurchasingOpaRuntime.evaluate input with
            | Error error ->
                { accepted = None
                  status = "unavailable"
                  summary = "OPA/Rego could not evaluate the canonical purchasing snapshot."
                  issues = [ error ]
                  implementation = "OPA/Rego v1.17.0 bundle" }
            | Ok output ->
                match PurchasingOpaRuntime.parseResult output with
                | Error error ->
                    { accepted = None
                      status = "invalid-result"
                      summary = "OPA/Rego returned an unreadable purchasing decision."
                      issues = [ error ]
                      implementation = "OPA/Rego v1.17.0 bundle" }
                | Ok(allow, issues) ->
                    { accepted = Some allow
                      status = if allow then "accepted" else "rejected"
                      summary =
                        if allow then
                            "Rego independently confirms optimal allocation, exact pricing, and current evidence policy."
                        else
                            "Rego rejects at least one allocation, pricing, or evidence policy obligation."
                      issues = issues
                      implementation = "OPA/Rego v1.17.0 exhaustive policy bundle" }
