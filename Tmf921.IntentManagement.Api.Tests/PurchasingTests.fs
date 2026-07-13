namespace Tmf921.IntentManagement.Api.Tests

open System
open System.Threading.Tasks
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Mvc
open Xunit
open Tmf921.IntentManagement.Api
open Tmf921.IntentManagement.Api.Controllers

type private FixedPurchasingClock(initial: DateTimeOffset) =
    let mutable value = initial

    member _.Advance(duration: TimeSpan) = value <- value.Add duration

    interface IPurchasingClock with
        member _.UtcNow = value

type private AcceptingPolicyEvaluator() =
    interface IPurchasingPolicyEvaluator with
        member _.Evaluate _ =
            { accepted = Some true
              status = "accepted"
              summary = "Accepted by the test policy lane."
              issues = []
              implementation = "test evaluator" }

type private DeterministicProofChecker(accepted: bool) =
    interface IPurchasingProofChecker with
        member _.Check input =
            let moduleText =
                $"module DeterministicPurchaseProof\n(* quantity={input.Context.Commercial.Quantity}; total={input.Quote.TotalCents} *)"

            { Accepted = accepted
              GeneratedModule = moduleText
              CheckerOutput = if accepted then "Verified deterministic purchasing proof." else "Rejected deterministic purchasing proof."
              CheckerVersion = "test-fstar"
              Issues = if accepted then [] else [ "The deterministic F* test checker rejected the module." ]
              ModuleHash = PurchasingDigest.sha256 moduleText
              ModelHash = PurchasingDigest.sha256 "test-purchasing-model" }

type private FixedPurchasingEventParser(event: PurchasingEvent) =
    interface IPurchasingEventParser with
        member _.Parse(_, _, _) =
            { Event = event
              Source = "test-parser" }

module private PurchasingTestHelpers =
    let at = DateTimeOffset(2026, 7, 10, 12, 0, 0, TimeSpan.Zero)

    let store () =
        let clock = FixedPurchasingClock(at)
        let store =
            PurchasingSessionStore(clock, AcceptingPolicyEvaluator(), DeterministicProofChecker(true))
            :> IPurchasingSessionStore
        clock, store

    let message text (session: PurchasingSessionView) (store: IPurchasingSessionStore) =
        match store.ApplyMessage(session.id, text) with
        | Ok updated -> updated
        | Error error -> failwithf "Unexpected purchasing error: %A" error

    let initial store session =
        message
            "Request 80 H100 GPUs in us-east-1 for 12 months for a confidential workload."
            session
            store

    let allocation (view: PurchasingSessionView) = view.allocation |> Option.get
    let quote (view: PurchasingSessionView) = view.quote |> Option.get

    let result = function
        | Ok value -> value
        | Error error -> failwithf "Unexpected result error: %A" error

type PurchasingAllocatorTests() =
    [<Fact>]
    member _.``80 GPU allocation and exact TCO match the worked example``() =
        let context = PurchasingCatalog.initialContext 80
        let allocation = PurchasingAllocator.allocate context.Commercial PurchasingCatalog.inventoryV1 |> Option.get
        let quote = PurchasingPricing.createQuote context.Commercial PurchasingCatalog.inventoryV1 allocation |> PurchasingTestHelpers.result

        Assert.Equal(16, allocation.ZoneA)
        Assert.Equal(34, allocation.ZoneB)
        Assert.Equal(30, allocation.ZoneC)
        Assert.True(allocation.Feasible)
        Assert.True(allocation.Optimal)
        Assert.Equal(86_064_000L, quote.ComputeTermCostCents)
        Assert.Equal(960_000L, quote.StorageTermCostCents)
        Assert.Equal(8_606_400L, quote.DiscountCents)
        Assert.Equal(78_417_600L, quote.TotalCents)

    [<Fact>]
    member _.``100 GPU allocation and exact TCO match the amended example``() =
        let context = PurchasingCatalog.initialContext 100
        let allocation = PurchasingAllocator.allocate context.Commercial PurchasingCatalog.inventoryV1 |> Option.get
        let quote = PurchasingPricing.createQuote context.Commercial PurchasingCatalog.inventoryV1 allocation |> PurchasingTestHelpers.result

        Assert.Equal(20, allocation.ZoneA)
        Assert.Equal(50, allocation.ZoneB)
        Assert.Equal(30, allocation.ZoneC)
        Assert.Equal(107_760_000L, quote.ComputeTermCostCents)
        Assert.Equal(1_200_000L, quote.StorageTermCostCents)
        Assert.Equal(10_776_000L, quote.DiscountCents)
        Assert.Equal(98_184_000L, quote.TotalCents)

    [<Fact>]
    member _.``allocator agrees with an independent bounded minimum oracle``() =
        let oracle (need: PurchasingCommercialNeed) (inventory: PurchasingInventorySnapshot) : int64 option =
            let zones = inventory.Zones |> List.toArray

            [ for zoneA in 0 .. zones[0].Capacity do
                  for zoneB in 0 .. zones[1].Capacity do
                      for zoneC in 0 .. zones[2].Capacity do
                          let counts = [| zoneA; zoneB; zoneC |]
                          let total = counts |> Array.sum
                          let concentration =
                              counts
                              |> Array.forall (fun count ->
                                  count > 0
                                  && 5 * count >= need.Quantity
                                  && 2 * count <= need.Quantity)

                          if total = need.Quantity && concentration then
                              yield
                                  Array.map2
                                      (fun count zone -> int64 count * zone.PricePerGpuMonthCents)
                                      counts
                                      zones
                                  |> Array.sum ]
            |> List.sort
            |> List.tryHead

        for inventory in [ PurchasingCatalog.inventoryV1; PurchasingCatalog.inventoryV2 ] do
            for quantity in 1 .. 120 do
                let need = (PurchasingCatalog.initialContext quantity).Commercial
                let actual: PurchasingAllocation option = PurchasingAllocator.allocate need inventory
                let expected = oracle need inventory

                Assert.Equal(expected.IsSome, actual.IsSome)

                match expected, actual with
                | Some cost, Some allocation ->
                    Assert.Equal(cost, allocation.MonthlyComputeCostCents)
                    Assert.True(PurchasingAllocator.isOptimal need inventory allocation)
                | _ -> ()

    [<Fact>]
    member _.``quote rejects an allocation bound to another request revision``() =
        let need80 = (PurchasingCatalog.initialContext 80).Commercial
        let need100 = (PurchasingCatalog.initialContext 100).Commercial
        let allocation80 = PurchasingAllocator.allocate need80 PurchasingCatalog.inventoryV1 |> Option.get

        match PurchasingPricing.createQuote need100 PurchasingCatalog.inventoryV1 allocation80 with
        | Ok _ -> failwith "A stale allocation unexpectedly produced a quote."
        | Error message -> Assert.Contains("exact need", message)

type PurchasingCompositionTests() =
    [<Fact>]
    member _.``evidence from revision one cannot compose with revision two``() =
        let context80 = PurchasingCatalog.initialContext 80
        let allocation80 = PurchasingAllocator.allocate context80.Commercial PurchasingCatalog.inventoryV1 |> Option.get
        let quote80 = PurchasingPricing.createQuote context80.Commercial PurchasingCatalog.inventoryV1 allocation80 |> PurchasingTestHelpers.result
        let evidence80 = PurchasingAuthority.issueBundle PurchasingTestHelpers.at context80 PurchasingCatalog.inventoryV1 quote80

        let context100 = PurchasingCatalog.initialContext 100
        let allocation100 = PurchasingAllocator.allocate context100.Commercial PurchasingCatalog.inventoryV1 |> Option.get
        let quote100 = PurchasingPricing.createQuote context100.Commercial PurchasingCatalog.inventoryV1 allocation100 |> PurchasingTestHelpers.result

        let failures =
            PurchasingComposition.validate
                PurchasingTestHelpers.at
                context100
                PurchasingCatalog.inventoryV1
                allocation100
                quote100
                evidence80

        Assert.Contains(failures, fun failure -> failure.Code = "STALE_BUDGET")
        Assert.Contains(failures, fun failure -> failure.Code = "STALE_APPROVAL")
        Assert.DoesNotContain(failures, fun failure -> failure.Code = "STALE_SECURITY")

    [<Fact>]
    member _.``regulated purchase cannot compose without residency evidence``() =
        let context =
            { PurchasingCatalog.initialContext 100 with
                Workload = RegulatedUsHealthcare
                Profile = Regulated }

        let allocation = PurchasingAllocator.allocate context.Commercial PurchasingCatalog.inventoryV1 |> Option.get
        let quote = PurchasingPricing.createQuote context.Commercial PurchasingCatalog.inventoryV1 allocation |> PurchasingTestHelpers.result
        let complete = PurchasingAuthority.issueBundle PurchasingTestHelpers.at context PurchasingCatalog.inventoryV1 quote
        let incomplete = { complete with Residency = None }

        let failures =
            PurchasingComposition.validate
                PurchasingTestHelpers.at
                context
                PurchasingCatalog.inventoryV1
                allocation
                quote
                incomplete

        Assert.Contains(failures, fun failure -> failure.Code = "MISSING_RESIDENCY")

    [<Fact>]
    member _.``expired authoritative evidence cannot construct readiness``() =
        let context = PurchasingCatalog.initialContext 80
        let allocation = PurchasingAllocator.allocate context.Commercial PurchasingCatalog.inventoryV1 |> Option.get
        let quote = PurchasingPricing.createQuote context.Commercial PurchasingCatalog.inventoryV1 allocation |> PurchasingTestHelpers.result
        let evidence = PurchasingAuthority.issueBundle PurchasingTestHelpers.at context PurchasingCatalog.inventoryV1 quote
        let afterExpiry = PurchasingTestHelpers.at.AddHours(5.0)

        match PurchasingComposition.tryComposeReady afterExpiry context PurchasingCatalog.inventoryV1 allocation quote evidence with
        | Ok _ -> failwith "Expired evidence unexpectedly constructed readiness."
        | Error failures ->
            Assert.Contains(failures, fun failure -> failure.Code = "EXPIRED_BUDGET")
            Assert.Contains(failures, fun failure -> failure.Code = "EXPIRED_SECURITY")
            Assert.Contains(failures, fun failure -> failure.Code = "EXPIRED_APPROVAL")

type PurchasingProofCheckerTests() =
    let proofInput context inventory allocation quote evidence =
        { EvaluatedAt = PurchasingTestHelpers.at
          Context = context
          Inventory = inventory
          Allocation = allocation
          Quote = quote
          Evidence = evidence }

    [<Fact>]
    member _.``real FStar checker accepts the exact standard purchasing revision``() =
        let context = PurchasingCatalog.initialContext 80
        let inventory = PurchasingCatalog.inventoryV1
        let allocation = PurchasingAllocator.allocate context.Commercial inventory |> Option.get
        let quote = PurchasingPricing.createQuote context.Commercial inventory allocation |> PurchasingTestHelpers.result
        let evidence = PurchasingAuthority.issueBundle PurchasingTestHelpers.at context inventory quote
        let result = (FStarPurchasingProofChecker() :> IPurchasingProofChecker).Check(proofInput context inventory allocation quote evidence)

        Assert.True(result.Accepted, String.concat Environment.NewLine result.Issues + Environment.NewLine + result.CheckerOutput)
        Assert.Contains("optimal_allocation need inventory", result.GeneratedModule)
        Assert.Contains($"compute_term_cents = {quote.ComputeTermCostCents}", result.GeneratedModule)
        Assert.Contains("residency = None", result.GeneratedModule)
        Assert.Contains("provider_certified_offer public_contract", result.GeneratedModule)
        Assert.Contains("buyer_accepted_offer buyer_goal", result.GeneratedModule)
        Assert.Contains("F*", result.CheckerVersion)
        Assert.Equal(PurchasingDigest.sha256 result.GeneratedModule, result.ModuleHash)

    [<Fact>]
    member _.``real FStar checker includes and requires regulated residency``() =
        let context =
            { PurchasingCatalog.initialContext 100 with
                Workload = RegulatedUsHealthcare
                Profile = Regulated }

        let inventory = PurchasingCatalog.inventoryV1
        let allocation = PurchasingAllocator.allocate context.Commercial inventory |> Option.get
        let quote = PurchasingPricing.createQuote context.Commercial inventory allocation |> PurchasingTestHelpers.result
        let evidence = PurchasingAuthority.issueBundle PurchasingTestHelpers.at context inventory quote
        let result = (FStarPurchasingProofChecker() :> IPurchasingProofChecker).Check(proofInput context inventory allocation quote evidence)

        Assert.True(result.Accepted, String.concat Environment.NewLine result.Issues + Environment.NewLine + result.CheckerOutput)
        Assert.Contains("residency = Some residency_attestation", result.GeneratedModule)
        Assert.Contains(evidence.Residency.Value.Id, result.GeneratedModule)
        Assert.Contains("buyer_rejection_is_typed", result.GeneratedModule)

    [<Fact>]
    member _.``real FStar checker rejects a forged quote total``() =
        let context = PurchasingCatalog.initialContext 80
        let inventory = PurchasingCatalog.inventoryV1
        let allocation = PurchasingAllocator.allocate context.Commercial inventory |> Option.get
        let exactQuote = PurchasingPricing.createQuote context.Commercial inventory allocation |> PurchasingTestHelpers.result
        let forgedQuote = { exactQuote with TotalCents = exactQuote.TotalCents + 1L }
        let evidence = PurchasingAuthority.issueBundle PurchasingTestHelpers.at context inventory forgedQuote
        let result =
            (FStarPurchasingProofChecker() :> IPurchasingProofChecker).Check(
                proofInput context inventory allocation forgedQuote evidence
            )

        Assert.False(result.Accepted)
        Assert.Contains($"total_term_cents = {forgedQuote.TotalCents}", result.GeneratedModule)
        Assert.NotEmpty(result.Issues)

type PurchasingSessionTests() =
    [<Fact>]
    member _.``live parser without an API key changes no state and asks for clarification``() =
        let parser = PurchasingEventParser(None, "gpt-5-mini", 1) :> IPurchasingEventParser
        let parsed = parser.Parse("live", false, "Make the purchase strategically balanced.")

        Assert.Equal("configuration", parsed.Source)

        match parsed.Event with
        | ClarificationRequired(Some message) -> Assert.Contains("OPENAI_API_KEY", message)
        | event -> failwithf "Expected a no-key clarification, got %A." event

    [<Fact>]
    member _.``live parser remains deterministic for explicit guided events``() =
        let parser = PurchasingEventParser(None, "gpt-5-mini", 1) :> IPurchasingEventParser
        let parsed = parser.Parse("live", false, "Request 80 H100 GPUs.")

        Assert.Equal("deterministic", parsed.Source)
        Assert.Equal(StartPurchase 80, parsed.Event)

    [<Fact>]
    member _.``live structured event proposal can amend but cannot supply evidence``() =
        let clock = FixedPurchasingClock(PurchasingTestHelpers.at)
        let parser = FixedPurchasingEventParser(ChangeQuantity 100)
        let store =
            PurchasingSessionStore(
                clock,
                AcceptingPolicyEvaluator(),
                DeterministicProofChecker(true),
                parser
            )
            :> IPurchasingSessionStore

        let created = store.Create(Some "live")
        let initial = PurchasingTestHelpers.initial store created
        let amended = PurchasingTestHelpers.message "Please scale this appropriately." initial store

        Assert.Equal(2, amended.revision)
        Assert.Equal(100, amended.currentRequest.Value.quantity)
        Assert.Contains(amended.evidence, fun node -> node.kind = "budget" && node.source = "Mock Budget Service")
        Assert.DoesNotContain(amended.evidence, fun node -> node.source = "live-model")

    [<Fact>]
    member _.``session readiness and commit require an accepted FStar result``() =
        let clock = FixedPurchasingClock(PurchasingTestHelpers.at)
        let store =
            PurchasingSessionStore(clock, AcceptingPolicyEvaluator(), DeterministicProofChecker(false))
            :> IPurchasingSessionStore

        let revision = store.Create None |> PurchasingTestHelpers.initial store

        Assert.False(revision.ready)
        Assert.False(revision.revisions.Head.proofAccepted)
        Assert.Equal(Some false, revision.comparisons.Value.dependentTypes.accepted)
        Assert.Equal(Some true, revision.comparisons.Value.procedural.accepted)
        Assert.Equal("Rejected deterministic purchasing proof.", revision.audit.checkerOutput)

        match store.Commit revision.id with
        | Error(PurchaseNotReady failures) ->
            Assert.Contains(failures, fun failure -> failure.Code = "FSTAR_PROOF_REJECTED")
        | value -> failwithf "Rejected proof unexpectedly reached commit: %A" value

    [<Fact>]
    member _.``two bots reject the preferred offer and settle on the typed fallback``() =
        let _, store = PurchasingTestHelpers.store ()
        let created = store.Create(Some "guided")
        let preferred =
            PurchasingTestHelpers.message
                "Bot B requests its preferred 100 H100 GPUs in us-east-1 for 12 months for regulated US healthcare data."
                created
                store
        let preferredSecurity = preferred.evidence |> List.find (fun node -> node.kind = "security")

        Assert.Equal("nimbus-h100-public-v1", preferred.publicContract.id)
        Assert.Equal(100, preferred.buyerGoal.preferredQuantity)
        Assert.Equal(80, preferred.buyerGoal.minimumAcceptableQuantity)
        Assert.Equal(80_000_000L, preferred.buyerGoal.maximumTotalCents)
        Assert.Equal(1, preferred.revision)
        Assert.Equal<int list>([ 20; 50; 30 ], [ (PurchasingTestHelpers.allocation preferred).zoneA; (PurchasingTestHelpers.allocation preferred).zoneB; (PurchasingTestHelpers.allocation preferred).zoneC ])
        Assert.False(preferred.ready)
        Assert.True(preferred.revisions.Head.proofAccepted)
        Assert.False(preferred.revisions.Head.buyerAccepted)
        Assert.Equal("buyer-counteroffer-required", preferred.stage)
        Assert.Contains("delegated", preferred.nextMissingObligation.Value)
        Assert.True(preferred.providerCommitment.Value.privateStateRedacted)
        Assert.All(preferred.inventory.Value.zones, fun zone ->
            Assert.Equal(0, zone.capacity)
            Assert.Equal(0L, zone.pricePerGpuMonthCents))
        Assert.All((PurchasingTestHelpers.allocation preferred).lines, fun line ->
            Assert.Equal(0, line.capacity)
            Assert.Equal(0L, line.pricePerGpuMonthCents))

        let settled =
            PurchasingTestHelpers.message
                "Bot B counters with its minimum acceptable 80 GPUs under the same public contract."
                preferred
                store
        let settledSecurity = settled.evidence |> List.find (fun node -> node.id = preferredSecurity.id)

        Assert.Equal(2, settled.revision)
        Assert.Equal<int list>([ 16; 34; 30 ], [ (PurchasingTestHelpers.allocation settled).zoneA; (PurchasingTestHelpers.allocation settled).zoneB; (PurchasingTestHelpers.allocation settled).zoneC ])
        Assert.Equal("reused", settledSecurity.status)
        Assert.Contains(settled.evidence, fun node -> node.kind = "residency" && node.status = "reused")
        Assert.Contains(settled.evidence, fun node -> node.kind = "allocation" && node.status = "invalidated")
        Assert.Contains(settled.evidence, fun node -> node.kind = "budget" && node.status = "invalidated")
        Assert.Contains(settled.evidence, fun node -> node.kind = "approval" && node.status = "invalidated")
        Assert.True(settled.ready)
        Assert.True(settled.revisions |> List.last |> fun revision -> revision.buyerAccepted)
        Assert.Equal("settled-awaiting-supervisor", settled.stage)
        Assert.Contains(settled.transcript, fun message -> message.actor = "provider-bot-a" && message.kind = "certified-offer")
        Assert.Contains(settled.transcript, fun message -> message.actor = "consumer-bot-b" && message.kind = "settled")

    [<Fact>]
    member _.``inventory revision invalidates allocation quote budget and approval``() =
        let _, store = PurchasingTestHelpers.store ()
        let initial = store.Create None |> PurchasingTestHelpers.initial store
        let previousAllocation = (PurchasingTestHelpers.allocation initial).id
        let previousSecurity = initial.evidence |> List.find (fun node -> node.kind = "security")
        let previousCommitment = initial.providerCommitment.Value.digest

        let changed = PurchasingTestHelpers.message "Use the new inventory capacity snapshot." initial store
        let nextAllocation = PurchasingTestHelpers.allocation changed

        Assert.Equal(2, changed.inventory |> Option.get |> fun inventory -> inventory.version)
        Assert.NotEqual<string>(previousAllocation, nextAllocation.id)
        Assert.NotEqual<string>(previousCommitment, changed.providerCommitment.Value.digest)
        Assert.Equal<int list>([ 20; 40; 20 ], [ nextAllocation.zoneA; nextAllocation.zoneB; nextAllocation.zoneC ])
        Assert.Contains(changed.evidence, fun node -> node.id = previousAllocation && node.status = "invalidated")
        Assert.Contains(changed.evidence, fun node -> node.id = previousSecurity.id && node.status = "reused")

    [<Fact>]
    member _.``chat approval remains untrusted and creates no authoritative witness``() =
        let _, store = PurchasingTestHelpers.store ()
        let created = store.Create None
        let claimed = PurchasingTestHelpers.message "Alice approves this purchase." created store

        Assert.Equal(0, claimed.revision)
        Assert.False(claimed.ready)
        Assert.Single(claimed.evidence) |> ignore
        Assert.Equal("approval-claim", claimed.evidence.Head.kind)
        Assert.Equal("untrusted", claimed.evidence.Head.status)
        Assert.Equal("buyer chat", claimed.evidence.Head.source)

    [<Fact>]
    member _.``chat budget remains untrusted and creates no reservation``() =
        let _, store = PurchasingTestHelpers.store ()
        let created = store.Create None
        let claimed = PurchasingTestHelpers.message "I have a one million dollar budget reservation." created store

        Assert.Equal(0, claimed.revision)
        Assert.False(claimed.ready)
        Assert.Single(claimed.evidence) |> ignore
        Assert.Equal("budget-claim", claimed.evidence.Head.kind)
        Assert.Equal("untrusted", claimed.evidence.Head.status)
        Assert.Equal("buyer chat", claimed.evidence.Head.source)

    [<Fact>]
    member _.``budget reservation is consumed exactly once under concurrent commits``() =
        let _, store = PurchasingTestHelpers.store ()
        let ready = store.Create None |> PurchasingTestHelpers.initial store

        let attempts =
            [| for _ in 1 .. 24 ->
                   Task.Run(fun () -> store.Commit ready.id) |]
            |> Task.WhenAll
            |> fun task -> task.GetAwaiter().GetResult()

        let successes = attempts |> Array.choose (function Ok value -> Some value | _ -> None)
        let alreadyIssued = attempts |> Array.choose (function Error(PurchaseAlreadyIssued id) -> Some id | _ -> None)

        Assert.Single(successes) |> ignore
        Assert.Equal(23, alreadyIssued.Length)
        let issued = successes[0]
        Assert.True(issued.issuedOrder.IsSome)
        Assert.Contains(issued.evidence, fun node -> node.kind = "budget" && node.status = "consumed")
        Assert.Single(alreadyIssued |> Array.distinct) |> ignore

    [<Fact>]
    member _.``full offline bot negotiation requires supervisor authorization``() =
        let _, store = PurchasingTestHelpers.store ()
        let created = store.Create None
        let preferred = PurchasingTestHelpers.message "Request 100 H100 GPUs for regulated healthcare." created store
        let settled = PurchasingTestHelpers.message "Counter with 80 H100 GPUs." preferred store
        let issued = PurchasingTestHelpers.message "Human supervisor approves and confirms purchase." settled store

        Assert.Equal("issued", issued.stage)
        Assert.True(issued.issuedOrder.IsSome)
        Assert.Equal(78_417_600L, issued.issuedOrder.Value.totalCents)
        Assert.Equal(4, issued.issuedOrder.Value.attestationIds.Length)
        Assert.Equal("human-supervisor", issued.issuedOrder.Value.supervisorId)
        Assert.NotEmpty(issued.issuedOrder.Value.agreementDigest)
        Assert.Contains(issued.issuedOrder.Value.moduleHashes, fun hash -> hash.name = "fstar-model" && hash.value <> "missing")
        Assert.Contains(issued.issuedOrder.Value.moduleHashes, fun hash -> hash.name = "opa-policy" && hash.value <> "missing")
        Assert.Contains(issued.issuedOrder.Value.moduleHashes, fun hash -> hash.name = "json-schema" && hash.value <> "missing")

type PurchasingControllerTests() =
    let createController () =
        let _, store = PurchasingTestHelpers.store ()
        let controller = PurchasingController(store)
        let context = DefaultHttpContext()
        context.Request.Scheme <- "https"
        context.Request.Host <- HostString("example.test")
        context.Request.Path <- PathString("/api/purchasing/v1/sessions")
        controller.ControllerContext <- ControllerContext(HttpContext = context)
        store, controller

    [<Fact>]
    member _.``session controller supports create get message and delete``() =
        let _, controller = createController ()
        let createdResult = controller.Create({ mode = Some "guided" }) |> Assert.IsType<ObjectResult>
        Assert.Equal(201, createdResult.StatusCode.Value)
        let created = Assert.IsType<PurchasingSessionView>(createdResult.Value)

        let messageResult =
            controller.Message(
                created.id,
                { text = "Request 80 H100 GPUs in us-east-1 for 12 months." }
            )
            |> Assert.IsType<OkObjectResult>

        let updated = Assert.IsType<PurchasingSessionView>(messageResult.Value)
        Assert.True(updated.ready)

        controller.Get(created.id) |> Assert.IsType<OkObjectResult> |> ignore
        controller.Delete(created.id) |> Assert.IsType<NoContentResult> |> ignore
        controller.Get(created.id) |> Assert.IsType<NotFoundObjectResult> |> ignore
