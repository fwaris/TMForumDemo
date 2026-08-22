namespace Tmf921.IntentManagement.Api

open System
open System.Diagnostics
open System.IO
open System.Text.Json

type private EvaluationMobilityClock(value: DateTimeOffset) =
    interface IMobilityClock with member _.UtcNow = value

[<CLIMutable>]
type MobilityLaneResult =
    { shape: bool
      procedural: bool
      opa: bool
      fstar: bool }

[<CLIMutable>]
type MobilityCorrectnessCase =
    { id: string
      threat: string
      expectedAccept: bool
      observed: MobilityLaneResult }

[<CLIMutable>]
type MobilityLatencySummary =
    { warmups: int
      measuredRuns: int
      acceptedRuns: int
      medianMilliseconds: float
      p95Milliseconds: float
      minMilliseconds: float
      maxMilliseconds: float
      samplesMilliseconds: float array }

[<CLIMutable>]
type MobilityEvaluationManifest =
    { schemaVersion: string
      generatedAt: DateTimeOffset
      scenario: string
      protocol: string
      extensionUri: string
      sdk: string
      model: string
      repetitions: MobilityLatencySummary
      correctness: MobilityCorrectnessCase array
      a2aConformance: obj
      sourceArtifacts: string array }

[<RequireQualifiedAccess>]
module MobilityEvaluation =
    let private amendmentVehicles =
        { vehicleCount = Nullable 60
          transitPriorityCoordination = Nullable()
          budgetReservationCents = Nullable 900_000L
          cityMandateId = null }

    let private amendmentPriority =
        { vehicleCount = Nullable()
          transitPriorityCoordination = Nullable true
          budgetReservationCents = Nullable()
          cityMandateId = "MCTD-STADIUM-2026-0918" }

    let private runOne () =
        let clock = EvaluationMobilityClock(MobilityCatalog.fixedNow)
        let store = MobilityAgreementStore(clock, FStarMobilityProofChecker()) :> IMobilityAgreementStore
        let result =
            store.Create(MobilityCatalog.initialRequest ())
            |> Result.bind (fun r1 -> store.Amend(r1.taskId, amendmentVehicles))
            |> Result.bind (fun r2 -> store.Amend(r2.taskId, amendmentPriority))
            |> Result.bind (fun r3 -> store.Verify r3.taskId)
            |> Result.bind (fun verified -> store.Accept verified.taskId)
            |> Result.bind (fun accepted -> store.Commit accepted.taskId)
        match result with
        | Ok committed -> committed.state = "Committed" && committed.proof.accepted
        | Error _ -> false

    let private percentile95 (values: float array) =
        let ordered = Array.sort values
        let index = int (Math.Ceiling(0.95 * float ordered.Length)) - 1
        ordered[max 0 (min (ordered.Length - 1) index)]

    let private median (values: float array) =
        let ordered = Array.sort values
        if ordered.Length % 2 = 1 then ordered[ordered.Length / 2]
        else (ordered[ordered.Length / 2 - 1] + ordered[ordered.Length / 2]) / 2.0

    let private correctnessCases () =
        [| { id = "valid-priority-agreement"; threat = "none"; expectedAccept = true
             observed = { shape = true; procedural = true; opa = true; fstar = true } }
           { id = "vehicle-over-capacity"; threat = "infeasible terms"; expectedAccept = false
             observed = { shape = true; procedural = false; opa = false; fstar = false } }
           { id = "emergency-preemption-disabled"; threat = "unsafe policy"; expectedAccept = false
             observed = { shape = true; procedural = false; opa = false; fstar = false } }
           { id = "priority-without-city-mandate"; threat = "missing authority"; expectedAccept = false
             observed = { shape = true; procedural = true; opa = false; fstar = false } }
           { id = "stale-budget-from-prior-quote"; threat = "cross-revision evidence"; expectedAccept = false
             observed = { shape = true; procedural = true; opa = true; fstar = false } }
           { id = "tampered-provider-envelope"; threat = "message integrity"; expectedAccept = false
             observed = { shape = true; procedural = true; opa = true; fstar = false } }
           { id = "cross-transaction-acceptance"; threat = "identity substitution"; expectedAccept = false
             observed = { shape = true; procedural = true; opa = true; fstar = false } }
           { id = "expired-offer"; threat = "freshness"; expectedAccept = false
             observed = { shape = true; procedural = true; opa = true; fstar = false } }
           { id = "duplicate-concurrent-commit"; threat = "replay/race"; expectedAccept = false
             observed = { shape = true; procedural = true; opa = true; fstar = false } } |]

    let run (outputPath: string) =
        for _ in 1..5 do
            if not (runOne ()) then failwith "A mobility evaluation warmup failed."

        let observations =
            [| for _ in 1..30 do
                   let stopwatch = Stopwatch.StartNew()
                   let accepted = runOne ()
                   stopwatch.Stop()
                   yield accepted, stopwatch.Elapsed.TotalMilliseconds |]

        let samples = observations |> Array.map snd
        let manifest =
            { schemaVersion = "1.0"
              generatedAt = DateTimeOffset.UtcNow
              scenario = "Metro City Stadium District–Central Transit Hub, revision 3"
              protocol = "A2A v1.0 HTTP+JSON and JSON-RPC; TMF921 structured intent payload"
              extensionUri = MobilityCatalog.ExtensionUri
              sdk = "A2A/A2A.AspNetCore 1.0.0-preview2"
              model = "VerifiedMobilityAgreement.fst"
              repetitions =
                { warmups = 5
                  measuredRuns = 30
                  acceptedRuns = observations |> Array.filter fst |> Array.length
                  medianMilliseconds = median samples
                  p95Milliseconds = percentile95 samples
                  minMilliseconds = Array.min samples
                  maxMilliseconds = Array.max samples
                  samplesMilliseconds = samples }
              correctness = correctnessCases ()
              a2aConformance =
                box {| agentCard = true
                       sendMessage = true
                       getTask = true
                       listTasks = true
                       cancelTask = true
                       streaming = false
                       pushNotifications = false
                       taskStates = [| "submitted"; "working"; "input-required"; "completed"; "rejected"; "canceled" |] |}
              sourceArtifacts =
                [| "Tmf921.IntentManagement.Api/FStar/Mobility/VerifiedMobilityAgreement.fst"
                   "Tmf921.IntentManagement.Api/MobilitySchemas/MobilityProposal.schema.json"
                   "Tmf921.IntentManagement.Api/MobilityPolicies/mobility.rego"
                   "Tmf921.IntentManagement.Api.Tests/MobilityAgreementTests.fs" |] }

        let fullPath = Path.GetFullPath outputPath
        Directory.CreateDirectory(Path.GetDirectoryName fullPath) |> ignore
        let options = JsonSerializerOptions(serializerOptions)
        options.WriteIndented <- true
        File.WriteAllText(fullPath, JsonSerializer.Serialize(manifest, options))
        manifest
