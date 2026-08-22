namespace Tmf921.IntentManagement.Api.Tests

open System
open System.Threading.Tasks
open Xunit
open Tmf921.IntentManagement.Api

type private FixedMobilityClock(initial: DateTimeOffset) =
    let mutable current = initial
    member _.Advance value = current <- current.Add value
    interface IMobilityClock with member _.UtcNow = current

type private DeterministicMobilityProofChecker(accepted: bool) =
    interface IMobilityProofChecker with
        member _.Check(_, offer) =
            let moduleText = $"module DeterministicMobilityProof\nlet revision = {offer.Revision}"
            { Accepted = accepted
              GeneratedModule = moduleText
              CheckerOutput = if accepted then "All deterministic obligations discharged." else "Proof rejected."
              CheckerVersion = "test-fstar"
              Issues = if accepted then [] else [ "Proof rejected." ]
              ModuleHash = MobilityDigest.sha256 moduleText
              ModelHash = MobilityDigest.sha256 "test-mobility-model" }

module private MobilityTest =
    let clockStore accepted =
        let clock = FixedMobilityClock(MobilityCatalog.fixedNow)
        let store = MobilityAgreementStore(clock, DeterministicMobilityProofChecker(accepted)) :> IMobilityAgreementStore
        clock, store

    let ok = function | Ok value -> value | Error error -> failwithf "Unexpected mobility error: %A" error

    let create (store: IMobilityAgreementStore) : MobilityAgreementView = store.Create(MobilityCatalog.initialRequest ()) |> ok

    let amendVehicles (store: IMobilityAgreementStore) (view: MobilityAgreementView) : MobilityAgreementView =
        store.Amend(view.taskId, { vehicleCount = Nullable 60; transitPriorityCoordination = Nullable(); budgetReservationCents = Nullable 900_000L; cityMandateId = null }) |> ok

    let amendPriority (store: IMobilityAgreementStore) (view: MobilityAgreementView) : MobilityAgreementView =
        store.Amend(view.taskId, { vehicleCount = Nullable(); transitPriorityCoordination = Nullable true; budgetReservationCents = Nullable(); cityMandateId = "MCTD-STADIUM-2026-0918" }) |> ok

    let evidence kind (view: MobilityAgreementView) = view.evidence |> Array.find (fun value -> value.kind = kind)

type MobilityPricingTests() =
    [<Fact>]
    member _.``worked example prices are exact in cents``() =
        let initial = MobilityCatalog.initialRequest ()
        let terms =
            { Corridor = initial.corridor; ServiceStart = initial.serviceStart; ServiceEnd = initial.serviceEnd
              VehicleCount = initial.vehicleCount; RoadsideDeviceCount = initial.roadsideDeviceCount
              MaxLatencyMs = initial.maxLatencyMs; ReportingIntervalMinutes = initial.reportingIntervalMinutes
              PreserveEmergencyTraffic = initial.preserveEmergencyTraffic; TransitPriorityCoordination = initial.transitPriorityCoordination }
        let quote40 = MobilityPricing.calculate MobilityCatalog.fixedNow terms
        let quote60 = MobilityPricing.calculate MobilityCatalog.fixedNow { terms with VehicleCount = 60 }
        Assert.Equal(632_000L, quote40.TotalCents)
        Assert.Equal(872_000L, quote60.TotalCents)
        Assert.Equal(80_000L, quote40.FixedCents)

    [<Fact>]
    member _.``unsafe or infeasible terms are rejected``() =
        let initial = MobilityCatalog.initialRequest ()
        let terms =
            { Corridor = initial.corridor; ServiceStart = initial.serviceStart; ServiceEnd = initial.serviceEnd
              VehicleCount = 81; RoadsideDeviceCount = initial.roadsideDeviceCount; MaxLatencyMs = 10
              ReportingIntervalMinutes = 8; PreserveEmergencyTraffic = false; TransitPriorityCoordination = false }
        let failures = MobilityRules.validateTerms terms
        Assert.Contains(failures, fun value -> value.code = "VEHICLE_CAPACITY")
        Assert.Contains(failures, fun value -> value.code = "LATENCY_BOUND")
        Assert.Contains(failures, fun value -> value.code = "EMERGENCY_PREEMPTION")

type MobilityAmendmentTests() =
    [<Fact>]
    member _.``vehicle amendment refreshes commercial evidence but reuses safety``() =
        let _, store = MobilityTest.clockStore true
        let r1 = MobilityTest.create store
        let r2 = MobilityTest.amendVehicles store r1
        Assert.Equal("Superseded", store.TryGet(r1.taskId).Value.state)
        Assert.Equal(r1.contextId, r2.contextId)
        Assert.False(r1.taskId = r2.taskId)
        Assert.Equal(2, r2.revision)
        Assert.Equal(872_000L, r2.offer.totalCents)
        Assert.Equal(1, (MobilityTest.evidence "safety" r2).reusedFromRevision.Value)
        Assert.False((MobilityTest.evidence "capacity" r2).reusedFromRevision.HasValue)
        Assert.False((MobilityTest.evidence "quote" r2).reusedFromRevision.HasValue)
        Assert.False((MobilityTest.evidence "budget" r2).reusedFromRevision.HasValue)

    [<Fact>]
    member _.``priority overlay reuses capacity quote and budget but refreshes safety and mandate``() =
        let _, store = MobilityTest.clockStore true
        let r2: MobilityAgreementView = MobilityTest.create store |> MobilityTest.amendVehicles store
        let r3: MobilityAgreementView = MobilityTest.amendPriority store r2
        Assert.Equal(3, r3.revision)
        Assert.True(r3.offer.transitPriorityCoordination)
        Assert.Equal(2, (MobilityTest.evidence "capacity" r3).reusedFromRevision.Value)
        Assert.Equal(2, (MobilityTest.evidence "quote" r3).reusedFromRevision.Value)
        Assert.Equal(2, (MobilityTest.evidence "budget" r3).reusedFromRevision.Value)
        Assert.False((MobilityTest.evidence "safety" r3).reusedFromRevision.HasValue)
        Assert.False((MobilityTest.evidence "cityMandate" r3).reusedFromRevision.HasValue)

    [<Fact>]
    member _.``priority overlay reuses the still-current quote as wall clock advances``() =
        let clock, store = MobilityTest.clockStore true
        let r2 = MobilityTest.create store |> MobilityTest.amendVehicles store
        clock.Advance(TimeSpan.FromSeconds 2.0)
        let r3 = MobilityTest.amendPriority store r2
        Assert.Equal(r2.offer.quoteId, r3.offer.quoteId)
        Assert.Equal(2, (MobilityTest.evidence "quote" r3).reusedFromRevision.Value)
        Assert.Equal(2, (MobilityTest.evidence "budget" r3).reusedFromRevision.Value)

    [<Fact>]
    member _.``priority overlay without city authority is rejected``() =
        let _, store = MobilityTest.clockStore true
        let r1 = MobilityTest.create store
        match store.Amend(r1.taskId, { vehicleCount = Nullable(); transitPriorityCoordination = Nullable true; budgetReservationCents = Nullable(); cityMandateId = null }) with
        | Ok _ -> failwith "Priority amendment unexpectedly succeeded without authority."
        | Error(MobilityInvalid failures) -> Assert.Contains(failures, fun value -> value.code = "MISSING_CITY_MANDATE")
        | Error other -> failwithf "Unexpected error: %A" other

type MobilityProtocolTests() =
    [<Fact>]
    member _.``only verified mutually signed offer can commit``() =
        let _, store = MobilityTest.clockStore true
        let r3 = MobilityTest.create store |> MobilityTest.amendVehicles store |> MobilityTest.amendPriority store
        match store.Commit r3.taskId with
        | Error(MobilityWrongState "OfferIssued") -> ()
        | value -> failwithf "Unexpected pre-accept commit result: %A" value
        let verified = store.Verify r3.taskId |> MobilityTest.ok
        Assert.True(verified.proof.accepted)
        let accepted = store.Accept r3.taskId |> MobilityTest.ok
        Assert.Equal("AcceptanceSigned", accepted.state)
        let committed = store.Commit r3.taskId |> MobilityTest.ok
        Assert.Equal("Committed", committed.state)
        Assert.Equal("completed", committed.a2aState)
        Assert.Equal(60, committed.reservation.vehicleCount)
        Assert.Equal(committed.offer.offerDigest, committed.reservation.contractDigest)

    [<Fact>]
    member _.``proof rejection cannot mint the checked capability``() =
        let _, store = MobilityTest.clockStore false
        let view = MobilityTest.create store
        match store.Verify view.taskId with
        | Error(MobilityInvalid failures) -> Assert.Contains(failures, fun value -> value.code = "FSTAR_REJECTED")
        | value -> failwithf "Unexpected result: %A" value

    [<Fact>]
    member _.``expired provider envelope cannot be verified``() =
        let clock, store = MobilityTest.clockStore true
        let view = MobilityTest.create store
        clock.Advance(TimeSpan.FromMinutes 31.0)
        match store.Verify view.taskId with
        | Error(MobilitySignatureRejected _) -> ()
        | value -> failwithf "Unexpected result: %A" value

    [<Fact>]
    member _.``duplicate and concurrent commits consume reservation once``() =
        let _, store = MobilityTest.clockStore true
        let view = MobilityTest.create store
        store.Verify view.taskId |> MobilityTest.ok |> ignore
        store.Accept view.taskId |> MobilityTest.ok |> ignore
        let attempts =
            [| for _ in 1..8 -> Task.Run(fun () -> store.Commit view.taskId) |]
        Task.WaitAll(attempts |> Array.map (fun value -> value :> Task))
        let successes = attempts |> Array.filter (fun value -> match value.Result with | Ok _ -> true | _ -> false)
        Assert.Single(successes) |> ignore
        Assert.Equal(40, store.Demo().capacityRemaining)
        Assert.Equal(632_000L, store.Demo().committedBudgetCents)

type MobilityRealFStarTests() =
    [<Fact>]
    member _.``real FStar checker accepts exact priority agreement``() =
        let clock = FixedMobilityClock(MobilityCatalog.fixedNow)
        let store = MobilityAgreementStore(clock, FStarMobilityProofChecker()) :> IMobilityAgreementStore
        let r3 = MobilityTest.create store |> MobilityTest.amendVehicles store |> MobilityTest.amendPriority store
        let verified = store.Verify r3.taskId |> MobilityTest.ok
        Assert.True(verified.proof.accepted, String.concat Environment.NewLine verified.proof.issues)
        Assert.Contains("checked_offer contract proposal service_quote", verified.proof.generatedFStar)
        Assert.Contains("F*", verified.proof.checkerVersion)
