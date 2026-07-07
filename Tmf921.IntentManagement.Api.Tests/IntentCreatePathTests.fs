namespace Tmf921.IntentManagement.Api.Tests

open System.Threading.Tasks
open System.Linq
open Microsoft.AspNetCore.Mvc
open Xunit
open Tmf921.IntentManagement.Api
open Tmf921.IntentManagement.Api.Tests.TestHelpers

type IntentCreatePathTests() =
    [<Fact>]
    member _.``POST intent admits accepted scenarios``() =
        let generator = generatorFromScenarioText ()
        let store, shellStore, controller = createIntentController generator
        let payload =
            DemoScenarios.scenarios
            |> List.find (fun scenario -> scenario.Id = "broadcast_success_01")
            |> fun scenario -> createIntentPayload scenario.Text

        let result = controller.Create(payload, null).GetAwaiter().GetResult()
        let created = Assert.IsType<CreatedAtRouteResult>(result)
        Assert.NotNull created

        let resource = store.List() |> List.exactlyOne
        let processing = shellStore.ProcessingRecords[resource.Id]

        Assert.Equal(Some "provider_admitted", processing.AdmissionOutcome)
        Assert.Equal(ProcessingStatus.Checked, processing.Status)

    [<Fact>]
    member _.``POST intent rejects TM-invalid scenarios``() =
        let generator = generatorFromScenarioText ()
        let store, shellStore, controller = createIntentController generator
        let payload =
            DemoScenarios.scenarios
            |> List.find (fun scenario -> scenario.Id = "broadcast_fail_tm_01")
            |> fun scenario -> createIntentPayload scenario.Text

        controller.Create(payload, null).GetAwaiter().GetResult() |> ignore

        let resource = store.List() |> List.exactlyOne
        let processing = shellStore.ProcessingRecords[resource.Id]

        Assert.Equal(Some "measurable_intent", processing.FirstFailedWitness)
        Assert.Equal(ProcessingStatus.Rejected, processing.Status)

    [<Fact>]
    member _.``POST intent rejects provider-invalid scenarios``() =
        let generator = generatorFromScenarioText ()
        let store, shellStore, controller = createIntentController generator
        let payload =
            DemoScenarios.scenarios
            |> List.find (fun scenario -> scenario.Id = "critical_fail_capacity_01")
            |> fun scenario -> createIntentPayload scenario.Text

        controller.Create(payload, null).GetAwaiter().GetResult() |> ignore

        let resource = store.List() |> List.exactlyOne
        let processing = shellStore.ProcessingRecords[resource.Id]

        Assert.Equal(Some "capacity_checked_intent", processing.FirstFailedWitness)
        Assert.Equal(ProcessingStatus.Rejected, processing.Status)

    [<Fact>]
    member _.``POST intent admits paired device latency scenario at budget edge``() =
        let generator = generatorFromScenarioText ()
        let store, shellStore, controller = createIntentController generator
        let payload =
            DemoScenarios.scenarios
            |> List.find (fun scenario -> scenario.Id = "broadcast_load_latency_accept_01")
            |> fun scenario -> createIntentPayload scenario.Text

        controller.Create(payload, null).GetAwaiter().GetResult() |> ignore

        let resource = store.List() |> List.exactlyOne
        let processing = shellStore.ProcessingRecords[resource.Id]

        Assert.Equal<string option>(None, processing.FirstFailedWitness)
        Assert.Equal(Some "provider_admitted", processing.AdmissionOutcome)
        Assert.Equal(Some "passed", processing.TmWitnessStatus)
        Assert.Equal(Some "passed", processing.ProviderWitnessStatus)
        Assert.Equal(ProcessingStatus.Checked, processing.Status)

    [<Fact>]
    member _.``POST intent rejects paired device latency scenario at computed pressure``() =
        let generator = generatorFromScenarioText ()
        let store, shellStore, controller = createIntentController generator
        let payload =
            DemoScenarios.scenarios
            |> List.find (fun scenario -> scenario.Id = "broadcast_load_latency_reject_01")
            |> fun scenario -> createIntentPayload scenario.Text

        controller.Create(payload, null).GetAwaiter().GetResult() |> ignore

        let resource = store.List() |> List.exactlyOne
        let processing = shellStore.ProcessingRecords[resource.Id]

        Assert.Equal(Some "load_latency_checked_intent", processing.FirstFailedWitness)
        Assert.Equal(Some "tm_validated_only", processing.AdmissionOutcome)
        Assert.Equal(Some "passed", processing.TmWitnessStatus)
        Assert.Equal(Some "failed", processing.ProviderWitnessStatus)
        Assert.Equal(ProcessingStatus.Rejected, processing.Status)

    [<Fact>]
    member _.``POST intent treats reversed windows as provider-side failures``() =
        let generator = generatorFromScenarioText ()
        let store, shellStore, controller = createIntentController generator
        let payload =
            DemoScenarios.scenarios
            |> List.find (fun scenario -> scenario.Id = "broadcast_fail_window_01")
            |> fun scenario -> createIntentPayload scenario.Text

        controller.Create(payload, null).GetAwaiter().GetResult() |> ignore

        let resource = store.List() |> List.exactlyOne
        let processing = shellStore.ProcessingRecords[resource.Id]

        Assert.Equal(Some "window_checked_intent", processing.FirstFailedWitness)
        Assert.Equal(Some "tm_validated_only", processing.AdmissionOutcome)
        Assert.Equal(Some "passed", processing.TmWitnessStatus)
        Assert.Equal(Some "failed", processing.ProviderWitnessStatus)
        Assert.Equal(ProcessingStatus.Rejected, processing.Status)

    [<Fact>]
    member _.``POST intent retries after downstream admission failure``() =
        let invalidIntent =
            DemoScenarios.scenarios
            |> List.find (fun scenario -> scenario.Id = "broadcast_fail_tm_01")
            |> fun scenario -> scenario.ReferenceIntent |> Option.get

        let validIntent =
            DemoScenarios.scenarios
            |> List.find (fun scenario -> scenario.Id = "broadcast_success_01")
            |> fun scenario -> scenario.ReferenceIntent |> Option.get

        let mutable callCount = 0
        let contexts = ResizeArray<RawIntentGenerationContext>()

        let generator =
            DelegateRawIntentGenerator(fun context _ ->
                callCount <- callCount + 1
                contexts.Add context

                match callCount with
                | 1 -> parsedLiveResultFromIntent invalidIntent
                | 2 -> parsedLiveResultFromIntent validIntent
                | _ -> failwith "Unexpected additional checker retry")
            :> IRawIntentGenerator

        let store, shellStore, controller = createIntentController generator
        let payload =
            DemoScenarios.scenarios
            |> List.find (fun scenario -> scenario.Id = "broadcast_success_01")
            |> fun scenario -> createIntentPayload scenario.Text

        controller.Create(payload, null).GetAwaiter().GetResult() |> ignore

        let resource = store.List() |> List.exactlyOne
        let processing = shellStore.ProcessingRecords[resource.Id]

        Assert.Equal(2, callCount)
        Assert.Equal(2, contexts.Count)
        Assert.Empty contexts[0].RepairIssues
        Assert.NotEmpty contexts[1].RepairIssues
        Assert.Contains(contexts[1].RepairIssues, fun issue -> issue.Code = "DOWNSTREAM_ADMISSION_FAILURE")
        Assert.Equal(Some "provider_admitted", processing.AdmissionOutcome)
        Assert.Equal(ProcessingStatus.Checked, processing.Status)
        Assert.Equal(2, processing.LlmParse |> Option.map (fun metadata -> metadata.Attempts.Length) |> Option.defaultValue 0)

    [<Theory>]
    [<InlineData("Ford Field")>]
    [<InlineData("Cobo Hall")>]
    member _.``Unsupported venue passes TM validation and fails provider profile validation``(venueName: string) =
        let baseIntent =
            DemoScenarios.scenarios
            |> List.find (fun scenario -> scenario.Id = "broadcast_success_01")
            |> fun scenario -> scenario.ReferenceIntent |> Option.get

        let unsupportedVenueIntent =
            { baseIntent with
                TargetName = Some venueName }

        let mutable callCount = 0
        let contexts = ResizeArray<CompilerDiagnosticExplanationContext>()

        let generator =
            { new IRawIntentGenerator with
                member _.GenerateIntentModuleAsync(_, _, _) =
                    callCount <- callCount + 1
                    Task.FromResult(parsedLiveResultFromIntent unsupportedVenueIntent)

              interface ICompilerDiagnosticExplainer with
                  member _.ExplainCompilerFailureAsync(context, _) =
                      contexts.Add context
                      let targetName =
                          context.OperationalIntent
                          |> Option.bind (fun intent -> intent.TargetName)
                          |> Option.defaultValue "the submitted target"

                      Task.FromResult(
                          Some
                              { Code = "LLM_COMPILER_EXPLANATION"
                                Message = $"{targetName} is not mapped to an accepted provider profile for broadcast admission."
                                Details = Some "ProviderIntentAdmission.fst defines the supported venue-to-profile mapping." }
                      ) }

        let text =
            $"Provide a premium 5G broadcast service for the live event at {venueName} on April 25, 2026 from 18:00 to 22:00 America/Detroit. Support up to 200 production devices. Keep uplink latency under 20 ms. Send hourly compliance updates and immediate alerts if service quality degrades. Do not impact emergency-service traffic."

        let validation, pipeline, _ =
            DemoScenarios.validateWithLivePipelineAsync
                generator
                None
                text
            |> fun task -> task.GetAwaiter().GetResult()

        let processing = pipeline

        Assert.Equal(1, callCount)
        Assert.Equal(Some "passed", processing.TmWitnessStatus)
        Assert.Equal(Some "failed", processing.ProviderWitnessStatus)
        Assert.Equal(Some "profiled_intent", processing.FirstFailedWitness)
        Assert.Equal(Some "tm_validated_only", processing.AdmissionOutcome)
        Assert.Single contexts |> ignore
        Assert.Equal(Some "profiled_intent", contexts[0].FailedWitness)
        Assert.Equal(Some venueName, contexts[0].OperationalIntent |> Option.bind (fun intent -> intent.TargetName))
        Assert.Contains(processing.Diagnostics, fun issue ->
            issue.Code = "LLM_COMPILER_EXPLANATION"
            && issue.Message.Contains(venueName))
        Assert.True(validation.DependentTm.Accepted)
        Assert.Empty(validation.DependentTm.Issues)
        Assert.Equal(Some false, validation.DependentProvider.Accepted)
        Assert.Equal(Some "profiled_intent", validation.DependentProvider.FailedWitness)
        Assert.Contains(validation.DependentProvider.Issues, fun issue ->
            issue.Code = "LLM_COMPILER_EXPLANATION"
            && issue.Message.Contains(venueName))

    [<Fact>]
    member _.``Demo validation adds LLM compiler explanation after checker failure``() =
        let scenario =
            DemoScenarios.scenarios
            |> List.find (fun scenario -> scenario.Id = "critical_fail_capacity_01")

        let contexts = ResizeArray<CompilerDiagnosticExplanationContext>()

        let generator =
            { new IRawIntentGenerator with
                member _.GenerateIntentModuleAsync(_, _, _) =
                    failwith "The checked-in scenario reference should supply the intent module."

              interface ICompilerDiagnosticExplainer with
                  member _.ExplainCompilerFailureAsync(context, _) =
                      contexts.Add context

                      Task.FromResult(
                          Some
                              { Code = "LLM_COMPILER_EXPLANATION"
                                Message = "The selected clinical profile cannot support the requested device and endpoint capacity."
                                Details = None }
                      ) }

        let validation, pipeline, _ =
            DemoScenarios.validateWithLivePipelineAsync generator (Some scenario) scenario.Text
            |> fun task -> task.GetAwaiter().GetResult()

        Assert.Single contexts |> ignore
        Assert.Equal(Some "capacity_checked_intent", contexts[0].FailedWitness)
        Assert.False(System.String.IsNullOrWhiteSpace contexts[0].CompilerOutput)
        Assert.Contains(pipeline.Diagnostics, fun issue -> issue.Code = "LLM_COMPILER_EXPLANATION")
        Assert.Contains(
            validation.DependentProvider.Issues,
            fun issue ->
                issue.Code = "LLM_COMPILER_EXPLANATION"
                && issue.Message.Contains("clinical profile")
        )

    [<Fact>]
    member _.``Demo validation reports provider load latency issue and trace``() =
        let scenario =
            DemoScenarios.scenarios
            |> List.find (fun scenario -> scenario.Id = "broadcast_load_latency_reject_01")

        let generator = generatorFromScenarioText ()

        let validation, pipeline, _ =
            DemoScenarios.validateWithLivePipelineAsync generator (Some scenario) scenario.Text
            |> fun task -> task.GetAwaiter().GetResult()

        Assert.Equal(Some "load_latency_checked_intent", pipeline.FirstFailedWitness)
        Assert.Equal(Some "load_latency_checked_intent", validation.DependentProvider.FailedWitness)
        Assert.Contains(validation.DependentProvider.Issues, fun issue -> issue.Code = "PROVIDER_LOAD_LATENCY")
        Assert.Contains(
            validation.ConstraintTrace,
            fun stage ->
                stage.Stage = "Device/latency pressure"
                && stage.Witness = "load_latency_checked_intent"
                && stage.Status = "failed"
                && stage.Summary.Contains("Capacity and latency pass independently")
        )
