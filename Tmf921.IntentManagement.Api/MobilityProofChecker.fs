namespace Tmf921.IntentManagement.Api

open System
open System.IO
open System.Text

[<RequireQualifiedAccess>]
module private MobilityProofModule =
    let private quoted (value: string) =
        "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\""

    let private boolLiteral value = if value then "true" else "false"
    let private proposition value = if value then "True" else "False"
    let private epoch (value: DateTimeOffset) = value.ToUnixTimeSeconds()

    let generate (evaluatedAt: DateTimeOffset) (offer: MobilityOffer) =
        let identity = MobilityDigest.offer offer |> MobilityDigest.short |> _.ToUpperInvariant()
        let moduleName = "MobilityRevision_" + identity
        let mandateCurrent = offer.Evidence.CityMandate.IsSome
        let evidenceExpires =
            [ offer.Evidence.Capacity.ExpiresAt
              offer.Evidence.Safety.ExpiresAt
              offer.Evidence.Quote.ExpiresAt
              offer.Evidence.Budget.ExpiresAt
              yield! offer.Evidence.CityMandate |> Option.map _.ExpiresAt |> Option.toList ]
            |> List.min

        let hostBindings = MobilityRules.validateEvidence evaluatedAt offer |> List.isEmpty
        let providerSignatureShape =
            offer.ProviderSignature.Algorithm = "ES256"
            && offer.ProviderSignature.Role = "provider"
            && offer.ProviderSignature.PayloadDigest = MobilityDigest.offer offer

        let text =
            String.concat
                Environment.NewLine
                [ $"module {moduleName}"
                  ""
                  "open VerifiedMobilityAgreement"
                  ""
                  "(* Closed proof artifact for one exact A2A mobility offer revision. *)"
                  "let contract : mobility_contract ="
                  "  { corridor = " + quoted offer.Terms.Corridor + ";"
                  $"    start_epoch = {epoch offer.Terms.ServiceStart};"
                  $"    end_epoch = {epoch offer.Terms.ServiceEnd};"
                  $"    vehicle_count = {offer.Terms.VehicleCount};"
                  $"    roadside_device_count = {offer.Terms.RoadsideDeviceCount};"
                  $"    max_latency_ms = {offer.Terms.MaxLatencyMs};"
                  $"    reporting_interval_minutes = {offer.Terms.ReportingIntervalMinutes};"
                  $"    preserve_emergency_traffic = {boolLiteral offer.Terms.PreserveEmergencyTraffic};"
                  $"    transit_priority_coordination = {boolLiteral offer.Terms.TransitPriorityCoordination} }}"
                  ""
                  "let proposal : service_proposal contract ="
                  $"  {{ revision = {offer.Revision}; admissibility = () }}"
                  ""
                  "let service_quote : checked_quote contract ="
                  "  { quote_id = " + quoted offer.Quote.Id + ";"
                  $"    fixed_cents = {offer.Quote.FixedCents};"
                  $"    vehicle_hour_cents = {offer.Quote.VehicleHourCents};"
                  $"    endpoint_hour_cents = {offer.Quote.EndpointHourCents};"
                  $"    total_cents = {offer.Quote.TotalCents};"
                  $"    quote_valid_until_epoch = {epoch offer.Quote.ExpiresAt} }}"
                  ""
                  "let provider : provider_commitment contract proposal service_quote ="
                  "  { capacity_current = true;"
                  "    safety_current = true;"
                  "    quote_current = true;"
                  "    budget_current = true;"
                  $"    budget_reserved_cents = {offer.Evidence.Budget.AmountCents |> Option.defaultValue 0L};"
                  $"    mandate_current = {boolLiteral mandateCurrent};"
                  $"    provider_signature_valid = {boolLiteral providerSignatureShape};"
                  $"    evidence_valid_until_epoch = {epoch evidenceExpires} }}"
                  ""
                  "(* Host digests, subjects, and authoritative sources are checked before"
                  "   construction and reflected here as a closed proposition. *)"
                  $"let authoritative_host_bindings : squash ({proposition hostBindings}) = ()"
                  ""
                  "let checked : checked_offer contract proposal service_quote ="
                  $"  {{ provider = provider; evaluated_at_epoch = {epoch evaluatedAt} }}"
                  "" ]

        moduleName, text

[<RequireQualifiedAccess>]
module private MobilityProofRuntime =
    let modelPath () =
        Path.Combine(repoRoot (), "Tmf921.IntentManagement.Api", "FStar", "Mobility", "VerifiedMobilityAgreement.fst")

    let checkerVersion =
        lazy
            match ShellTools.runProcess (ShellTools.fstarExecutable ()) "--version" with
            | Ok result when result.ExitCode = 0 -> result.Stdout.Trim()
            | Ok result -> result.Stderr.Trim()
            | Error error -> $"F* unavailable: {error.Message}"

    let output (result: ShellProcessResult) =
        [ if not (String.IsNullOrWhiteSpace result.Stdout) then "stdout:" + Environment.NewLine + result.Stdout.TrimEnd()
          if not (String.IsNullOrWhiteSpace result.Stderr) then "stderr:" + Environment.NewLine + result.Stderr.TrimEnd()
          $"exit-code: {result.ExitCode}" ]
        |> String.concat Environment.NewLine

type FStarMobilityProofChecker() =
    interface IMobilityProofChecker with
        member _.Check(evaluatedAt, offer) =
            let modelPath = MobilityProofRuntime.modelPath ()
            let modelHash = if File.Exists modelPath then File.ReadAllText(modelPath) |> MobilityDigest.sha256 else "missing"
            let moduleName, moduleText = MobilityProofModule.generate evaluatedAt offer
            let moduleHash = MobilityDigest.sha256 moduleText
            let version = MobilityProofRuntime.checkerVersion.Value

            if not (File.Exists modelPath) then
                { Accepted = false; GeneratedModule = moduleText; CheckerOutput = "Mobility F* model is missing."; CheckerVersion = version
                  Issues = [ "Mobility F* model is missing." ]; ModuleHash = moduleHash; ModelHash = modelHash }
            else
                let tempDir = Path.Combine(Path.GetTempPath(), "tmf921-mobility-fstar", Guid.NewGuid().ToString("N"))
                Directory.CreateDirectory tempDir |> ignore
                let modulePath = Path.Combine(tempDir, moduleName + ".fst")

                try
                    File.WriteAllText(modulePath, moduleText, UTF8Encoding(false))
                    let arguments =
                        [ ShellTools.fstarSmtArguments ()
                          $"--include \"{Path.GetDirectoryName modelPath}\""
                          $"\"{modulePath}\"" ]
                        |> List.filter (String.IsNullOrWhiteSpace >> not)
                        |> String.concat " "

                    match ShellTools.runProcess (ShellTools.fstarExecutable ()) arguments with
                    | Error error ->
                        let issue = $"The F* checker could not be started: {error.Message}"
                        { Accepted = false; GeneratedModule = moduleText; CheckerOutput = issue; CheckerVersion = version
                          Issues = [ issue ]; ModuleHash = moduleHash; ModelHash = modelHash }
                    | Ok result ->
                        let output = MobilityProofRuntime.output result
                        let issues =
                            if result.ExitCode = 0 then []
                            else
                                output.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
                                |> Seq.filter (fun line -> line.Contains("Error", StringComparison.OrdinalIgnoreCase))
                                |> Seq.truncate 20
                                |> Seq.toList
                                |> function | [] -> [ "The generated mobility module did not type-check." ] | values -> values

                        { Accepted = result.ExitCode = 0; GeneratedModule = moduleText; CheckerOutput = output; CheckerVersion = version
                          Issues = issues; ModuleHash = moduleHash; ModelHash = modelHash }
                finally
                    try Directory.Delete(tempDir, true) with _ -> ()
