namespace Tmf921.IntentManagement.Api

open System
open System.Collections.Concurrent
open System.Globalization
open System.IO
open System.Text.Json

// Canonical lower-camel records form the JSON input shared by OPA and other
// observational comparison lanes.
type PurchasingPolicyRequestInput =
    { assetSku: string
      region: string
      quantity: int
      months: int
      costCenter: string
      workload: string
      profile: string }

type PurchasingPolicyZoneInput =
    { name: string
      capacity: int
      pricePerGpuMonthCents: int64
      permitted: bool }

type PurchasingPolicyInventoryInput =
    { id: string
      version: int
      region: string
      zones: PurchasingPolicyZoneInput list }

type PurchasingPolicyAllocationInput =
    { id: string
      zoneA: int
      zoneB: int
      zoneC: int
      monthlyComputeCostCents: int64
      feasible: bool
      optimal: bool }

type PurchasingPolicyQuoteInput =
    { id: string
      vendor: string
      computeTermCostCents: int64
      storageTermCostCents: int64
      discountCents: int64
      totalCents: int64
      discountBasisPoints: int }

type PurchasingPolicyBudgetInput =
    { id: string
      subjectKey: string
      source: string
      quoteId: string
      amountCents: int64
      expiresAt: DateTimeOffset
      consumed: bool }

type PurchasingPolicySecurityInput =
    { id: string
      subjectKey: string
      source: string
      vendor: string
      region: string
      workload: string
      vendorRiskTier: int
      encryptionApproved: bool
      expiresAt: DateTimeOffset }

type PurchasingPolicyApprovalInput =
    { id: string
      subjectKey: string
      source: string
      quoteId: string
      roles: string list
      expiresAt: DateTimeOffset }

type PurchasingPolicyResidencyInput =
    { id: string
      subjectKey: string
      source: string
      allocationId: string
      region: string
      workload: string
      expiresAt: DateTimeOffset }

type PurchasingPolicyEvidenceInput =
    { budget: PurchasingPolicyBudgetInput
      security: PurchasingPolicySecurityInput
      approval: PurchasingPolicyApprovalInput
      residency: PurchasingPolicyResidencyInput option }

type PurchasingPolicyInput =
    { request: PurchasingPolicyRequestInput
      inventory: PurchasingPolicyInventoryInput
      allocation: PurchasingPolicyAllocationInput
      quote: PurchasingPolicyQuoteInput
      evidence: PurchasingPolicyEvidenceInput
      evaluatedAt: DateTimeOffset }

type PurchasingComparisonLaneView =
    { accepted: bool option
      status: string
      summary: string
      issues: string list
      implementation: string }

type IPurchasingPolicyEvaluator =
    abstract member Evaluate: PurchasingPolicyInput -> PurchasingComparisonLaneView

type UnavailablePurchasingPolicyEvaluator() =
    interface IPurchasingPolicyEvaluator with
        member _.Evaluate _ =
            { accepted = None
              status = "not-configured"
              summary = "OPA/Rego runner is not configured; the canonical snapshot is available to the policy adapter."
              issues = []
              implementation = "OPA/Rego external adapter" }

type IPurchasingClock =
    abstract member UtcNow: DateTimeOffset

type SystemPurchasingClock() =
    interface IPurchasingClock with
        member _.UtcNow = DateTimeOffset.UtcNow

type PurchasingMessageView =
    { id: string
      actor: string
      role: string
      kind: string
      text: string
      createdAt: DateTimeOffset }

type PurchasingRequestView =
    { assetSku: string
      quantity: int
      months: int
      region: string
      workload: string
      profile: string
      costCenter: string
      digest: string }

type PurchasingPublicContractView =
    { id: string
      version: string
      seller: string
      assetSku: string
      region: string
      quantityEnvelope: string
      placementGuarantee: string
      digest: string }

type PurchasingBuyerGoalView =
    { id: string
      preferredQuantity: int
      minimumAcceptableQuantity: int
      maximumTotalCents: int64
      maximumTotalDisplay: string
      requiredTermMonths: int
      workload: string
      digest: string }

type PurchasingProviderCommitmentView =
    { id: string
      contractId: string
      digest: string
      checkerModuleHash: string
      privateStateRedacted: bool }

type PurchasingZoneInventoryView =
    { name: string
      capacity: int
      pricePerGpuMonth: int64
      pricePerGpuMonthCents: int64
      pricePerGpuMonthDisplay: string
      permitted: bool }

type PurchasingInventoryView =
    { id: string
      version: int
      region: string
      digest: string
      zones: PurchasingZoneInventoryView list }

type PurchasingAllocationLineView =
    { zone: string
      count: int
      capacity: int
      pricePerGpuMonthCents: int64
      monthlyCostCents: int64
      monthlyCostDisplay: string }

type PurchasingAllocationView =
    { id: string
      zoneA: int
      zoneB: int
      zoneC: int
      lines: PurchasingAllocationLineView list
      monthlyComputeCost: int64
      monthlyComputeCostCents: int64
      monthlyComputeCostDisplay: string
      feasible: bool
      optimal: bool
      feasibleAlternativeCount: int
      needDigest: string
      inventoryDigest: string
      digest: string }

type PurchasingQuoteView =
    { id: string
      vendor: string
      computeTermCost: int64
      computeTermCostCents: int64
      computeTermCostDisplay: string
      storageTermCost: int64
      storageTermCostCents: int64
      storageTermCostDisplay: string
      discount: int64
      discountCents: int64
      discountDisplay: string
      total: int64
      totalCents: int64
      totalDisplay: string
      discountBasisPoints: int
      rounding: string
      allocationDigest: string
      digest: string }

type PurchasingEvidenceNodeView =
    { id: string
      kind: string
      label: string
      status: string
      subjectKey: string
      source: string
      reason: string option
      reused: bool
      dependsOn: string list
      expiresAt: DateTimeOffset option
      amountCents: int64 option
      authority: string option }

type PurchasingRevisionView =
    { revision: int
      request: PurchasingRequestView
      inventoryId: string
      allocationId: string
      quoteId: string
      evidenceIds: string list
      ready: bool
      proofAccepted: bool
      checkerVersion: string
      proofModuleHash: string
      proofIssues: string list
      buyerAccepted: bool
      providerCommitment: PurchasingProviderCommitmentView
      createdAt: DateTimeOffset
      change: string }

type PurchasingComparisonsView =
    { jsonSchema: PurchasingComparisonLaneView
      procedural: PurchasingComparisonLaneView
      opa: PurchasingComparisonLaneView
      dependentTypes: PurchasingComparisonLaneView
      fStar: PurchasingComparisonLaneView }

type PurchasingNextActionView =
    { id: string
      label: string
      message: string
      kind: string }

type PurchasingAuditHashView =
    { name: string
      value: string }

type PurchasingAuditView =
    { generatedFStar: string
      checkerOutput: string
      checkerVersion: string
      trustedComputingBase: string list
      hashes: PurchasingAuditHashView list }

type PurchasingIssuedOrderView =
    { id: string
      issuedAt: DateTimeOffset
      requestDigest: string
      inventoryDigest: string
      allocationDigest: string
      quoteDigest: string
      totalCents: int64
      totalDisplay: string
      certificateDigest: string
      agreementDigest: string
      supervisorId: string
      attestationIds: string list
      checkerVersion: string
      policyVersion: string
      moduleHashes: PurchasingAuditHashView list }

type PurchasingSessionView =
    { id: string
      sessionId: string
      revision: int
      mode: string
      stage: string
      createdAt: DateTimeOffset
      updatedAt: DateTimeOffset
      messages: PurchasingMessageView list
      transcript: PurchasingMessageView list
      publicContract: PurchasingPublicContractView
      buyerGoal: PurchasingBuyerGoalView
      providerCommitment: PurchasingProviderCommitmentView option
      currentRequest: PurchasingRequestView option
      request: PurchasingRequestView option
      inventory: PurchasingInventoryView option
      allocation: PurchasingAllocationView option
      quote: PurchasingQuoteView option
      revisions: PurchasingRevisionView list
      evidence: PurchasingEvidenceNodeView list
      evidenceGraph: PurchasingEvidenceNodeView list
      comparisons: PurchasingComparisonsView option
      suggestions: string list
      nextActions: PurchasingNextActionView list
      nextMissingObligation: string option
      ready: bool
      issuedOrder: PurchasingIssuedOrderView option
      audit: PurchasingAuditView }

[<CLIMutable>]
type CreatePurchasingSessionRequest =
    { mode: string option }

[<CLIMutable>]
type PurchasingMessageRequest =
    { text: string }

type PurchasingSessionError =
    | SessionNotFound of string
    | MessageRequired
    | PurchaseNotReady of PurchasingReadinessFailure list
    | PurchaseAlreadyIssued of string

type private PurchasingEvidenceStatus =
    | Active
    | Reused
    | Invalidated
    | Consumed
    | Untrusted

type private PurchasingEvidenceNode =
    { Id: string
      Kind: string
      Label: string
      Status: PurchasingEvidenceStatus
      SubjectKey: string
      Source: string
      Reason: string option
      DependsOn: string list
      ExpiresAt: DateTimeOffset option
      AmountCents: int64 option
      Authority: string option }

type private PurchasingMessage =
    { Id: string
      Actor: string
      Role: string
      Kind: string
      Text: string
      CreatedAt: DateTimeOffset }

type private PurchasingRevision =
    { Number: int
      Context: PurchasingContext
      Inventory: PurchasingInventorySnapshot
      Allocation: PurchasingAllocation
      Quote: PurchasingQuote
      Evidence: PurchasingEvidenceBundle
      EvidenceIds: string list
      Ready: bool
      Failures: PurchasingReadinessFailure list
      ProofCheck: PurchasingProofCheckResult
      ProviderCommitment: PurchasingProviderCommitment
      BuyerAccepted: bool
      CreatedAt: DateTimeOffset
      Change: string }

type private PurchasingSessionState =
    { Id: string
      Mode: string
      CreatedAt: DateTimeOffset
      UpdatedAt: DateTimeOffset
      Contract: PurchasingPublicContract
      BuyerGoal: PurchasingBuyerGoal
      Messages: PurchasingMessage list
      Revisions: PurchasingRevision list
      EvidenceCatalog: Map<string, PurchasingEvidenceNode>
      IssuedOrder: PurchasingIssuedOrderView option }

type private PurchasingSessionEntry(initial: PurchasingSessionState) =
    let gate = obj ()
    let mutable state = initial

    member _.Gate = gate

    member _.State
        with get () = state
        and set value = state <- value

[<RequireQualifiedAccess>]
module private PurchasingSessionFormatting =
    let money cents =
        let dollars = decimal cents / 100M
        dollars.ToString("C2", CultureInfo.GetCultureInfo("en-US"))

    let status = function
        | Active -> "active"
        | Reused -> "reused"
        | Invalidated -> "invalidated"
        | Consumed -> "consumed"
        | Untrusted -> "untrusted"

    let request (context: PurchasingContext) =
        { assetSku = context.Commercial.AssetSku
          quantity = context.Commercial.Quantity
          months = context.Commercial.Months
          region = context.Commercial.Region
          workload = PurchasingAuthority.workloadName context.Workload
          profile = PurchasingAuthority.profileName context.Profile
          costCenter = context.CostCenter
          digest = PurchasingDigest.need context.Commercial }

    let publicContract (contract: PurchasingPublicContract) =
        { id = contract.Id
          version = contract.Version
          seller = contract.Seller
          assetSku = contract.AssetSku
          region = contract.Region
          quantityEnvelope = $"{contract.MinimumQuantity}-{contract.MaximumQuantity} GPUs"
          placementGuarantee =
            $"{contract.RequiredZoneCount} zones; {contract.MinimumZoneSharePercent}-{contract.MaximumZoneSharePercent}%% per zone"
          digest = PurchasingDigest.publicContract contract }

    let buyerGoal (goal: PurchasingBuyerGoal) =
        { id = goal.Id
          preferredQuantity = goal.PreferredQuantity
          minimumAcceptableQuantity = goal.MinimumAcceptableQuantity
          maximumTotalCents = goal.MaximumTotalCents
          maximumTotalDisplay = money goal.MaximumTotalCents
          requiredTermMonths = goal.Months
          workload = "regulated-us-healthcare"
          digest = PurchasingDigest.buyerGoal goal }

    let providerCommitment (commitment: PurchasingProviderCommitment) =
        { id = commitment.Id
          contractId = commitment.ContractId
          digest = commitment.Digest
          checkerModuleHash = commitment.CheckerModuleHash
          privateStateRedacted = true }

    let inventory (snapshot: PurchasingInventorySnapshot) =
        { id = snapshot.Id
          version = snapshot.Version
          region = snapshot.Region
          digest = PurchasingDigest.inventory snapshot
          zones =
            snapshot.Zones
            |> List.map (fun zone ->
                { name = zone.Name
                  capacity = 0
                  pricePerGpuMonth = 0L
                  pricePerGpuMonthCents = 0L
                  pricePerGpuMonthDisplay = "private"
                  permitted = zone.Permitted }) }

    let allocation (snapshot: PurchasingInventorySnapshot) (value: PurchasingAllocation) =
        let counts = [ value.ZoneA; value.ZoneB; value.ZoneC ]

        let lines =
            List.zip snapshot.Zones counts
            |> List.map (fun (zone, count) ->
                { zone = zone.Name
                  count = count
                  capacity = 0
                  pricePerGpuMonthCents = 0L
                  monthlyCostCents = 0L
                  monthlyCostDisplay = "private" })

        { id = value.Id
          zoneA = value.ZoneA
          zoneB = value.ZoneB
          zoneC = value.ZoneC
          lines = lines
          monthlyComputeCost = value.MonthlyComputeCostCents
          monthlyComputeCostCents = value.MonthlyComputeCostCents
          monthlyComputeCostDisplay = money value.MonthlyComputeCostCents
          feasible = value.Feasible
          optimal = value.Optimal
          feasibleAlternativeCount = 0
          needDigest = value.NeedDigest
          inventoryDigest = value.InventoryDigest
          digest = PurchasingDigest.allocation value }

    let quote (value: PurchasingQuote) =
        { id = value.Id
          vendor = value.Vendor
          computeTermCost = value.ComputeTermCostCents
          computeTermCostCents = value.ComputeTermCostCents
          computeTermCostDisplay = money value.ComputeTermCostCents
          storageTermCost = value.StorageTermCostCents
          storageTermCostCents = value.StorageTermCostCents
          storageTermCostDisplay = money value.StorageTermCostCents
          discount = value.DiscountCents
          discountCents = value.DiscountCents
          discountDisplay = money value.DiscountCents
          total = value.TotalCents
          totalCents = value.TotalCents
          totalDisplay = money value.TotalCents
          discountBasisPoints = value.DiscountBasisPoints
          rounding = value.Rounding
          allocationDigest = value.AllocationDigest
          digest = PurchasingDigest.quote value }

    let evidence (node: PurchasingEvidenceNode) =
        { id = node.Id
          kind = node.Kind
          label = node.Label
          status = status node.Status
          subjectKey = node.SubjectKey
          source = node.Source
          reason = node.Reason
          reused = node.Status = Reused
          dependsOn = node.DependsOn
          expiresAt = node.ExpiresAt
          amountCents = node.AmountCents
          authority = node.Authority }

    let message (value: PurchasingMessage) =
        { id = value.Id
          actor = value.Actor
          role = value.Role
          kind = value.Kind
          text = value.Text
          createdAt = value.CreatedAt }

[<RequireQualifiedAccess>]
module private PurchasingPolicySnapshot =
    let create now (revision: PurchasingRevision) =
        let context = revision.Context
        let inventory = revision.Inventory
        let allocation = revision.Allocation
        let quote = revision.Quote

        { request =
            { assetSku = context.Commercial.AssetSku
              region = context.Commercial.Region
              quantity = context.Commercial.Quantity
              months = context.Commercial.Months
              costCenter = context.CostCenter
              workload = PurchasingAuthority.workloadName context.Workload
              profile = PurchasingAuthority.profileName context.Profile }
          inventory =
            { id = inventory.Id
              version = inventory.Version
              region = inventory.Region
              zones =
                inventory.Zones
                |> List.map (fun zone ->
                    { name = zone.Name
                      capacity = zone.Capacity
                      pricePerGpuMonthCents = zone.PricePerGpuMonthCents
                      permitted = zone.Permitted }) }
          allocation =
            { id = allocation.Id
              zoneA = allocation.ZoneA
              zoneB = allocation.ZoneB
              zoneC = allocation.ZoneC
              monthlyComputeCostCents = allocation.MonthlyComputeCostCents
              feasible = allocation.Feasible
              optimal = allocation.Optimal }
          quote =
            { id = quote.Id
              vendor = quote.Vendor
              computeTermCostCents = quote.ComputeTermCostCents
              storageTermCostCents = quote.StorageTermCostCents
              discountCents = quote.DiscountCents
              totalCents = quote.TotalCents
              discountBasisPoints = quote.DiscountBasisPoints }
          evidence =
            { budget =
                { id = revision.Evidence.Budget.Id
                  subjectKey = revision.Evidence.Budget.SubjectKey
                  source = revision.Evidence.Budget.Source
                  quoteId = quote.Id
                  amountCents = revision.Evidence.Budget.AmountCents |> Option.defaultValue 0L
                  expiresAt = revision.Evidence.Budget.ExpiresAt
                  consumed = false }
              security =
                { id = revision.Evidence.Security.Id
                  subjectKey = revision.Evidence.Security.SubjectKey
                  source = revision.Evidence.Security.Source
                  vendor = quote.Vendor
                  region = context.Commercial.Region
                  workload = PurchasingAuthority.workloadName context.Workload
                  vendorRiskTier = 2
                  encryptionApproved = true
                  expiresAt = revision.Evidence.Security.ExpiresAt }
              approval =
                { id = revision.Evidence.Approval.Id
                  subjectKey = revision.Evidence.Approval.SubjectKey
                  source = revision.Evidence.Approval.Source
                  quoteId = quote.Id
                  roles =
                    revision.Evidence.Approval.Authority
                    |> Option.map (fun authority -> authority.Split('+') |> Array.toList)
                    |> Option.defaultValue []
                  expiresAt = revision.Evidence.Approval.ExpiresAt }
              residency =
                revision.Evidence.Residency
                |> Option.map (fun residency ->
                    { id = residency.Id
                      subjectKey = residency.SubjectKey
                      source = residency.Source
                      allocationId = allocation.Id
                      region = context.Commercial.Region
                      workload = PurchasingAuthority.workloadName context.Workload
                      expiresAt = residency.ExpiresAt }) }
          evaluatedAt = now }

[<RequireQualifiedAccess>]
module private PurchasingJsonSchema =
    let private schema =
        lazy
            let path =
                Path.Combine(
                    repoRoot (),
                    "Tmf921.IntentManagement.Api",
                    "PurchasingSchemas",
                    "PurchaseSnapshot.schema.json"
                )

            File.ReadAllText path |> Json.Schema.JsonSchema.FromText

    let rec private collectIssues (element: JsonElement) =
        let nested =
            if element.ValueKind = JsonValueKind.Object then
                let mutable details = Unchecked.defaultof<JsonElement>

                if element.TryGetProperty("details", &details) && details.ValueKind = JsonValueKind.Array then
                    details.EnumerateArray() |> Seq.toList |> List.collect collectIssues
                else
                    []
            else
                []

        let local =
            if element.ValueKind = JsonValueKind.Object then
                let mutable errors = Unchecked.defaultof<JsonElement>

                if element.TryGetProperty("errors", &errors) && errors.ValueKind = JsonValueKind.Object then
                    let mutable location = Unchecked.defaultof<JsonElement>
                    let instanceLocation =
                        if element.TryGetProperty("instanceLocation", &location) then
                            location.GetString() |> Option.ofObj |> Option.defaultValue "$"
                        else
                            "$"

                    errors.EnumerateObject()
                    |> Seq.map (fun error ->
                        $"{error.Name}: {error.Value.ToString()} (instance: {instanceLocation})")
                    |> Seq.toList
                else
                    []
            else
                []

        local @ nested

    let evaluate (input: PurchasingPolicyInput) =
        try
            let options = Json.Schema.EvaluationOptions()
            options.OutputFormat <- Json.Schema.OutputFormat.List
            options.RequireFormatValidation <- true
            let instance = JsonSerializer.SerializeToElement(input, serializerOptions)
            let result = schema.Value.Evaluate(instance, options)
            let report = JsonSerializer.SerializeToElement(result.ToList(), serializerOptions)
            let issues =
                if result.IsValid then
                    []
                else
                    match collectIssues report |> List.distinct with
                    | [] -> [ "The canonical snapshot failed JSON Schema validation." ]
                    | values -> values

            { accepted = Some result.IsValid
              status = if result.IsValid then "accepted" else "rejected"
              summary =
                if result.IsValid then
                    "Draft 2020-12 accepted the canonical structure and local field bounds; it did not establish optimality or evidence binding."
                else
                    "Draft 2020-12 rejected the canonical structure or a local field bound."
              issues = issues
              implementation = "PurchasingSchemas/PurchaseSnapshot.schema.json (JsonSchema.Net)" }
        with ex ->
            { accepted = None
              status = "error"
              summary = "The JSON Schema comparison lane could not evaluate the canonical snapshot."
              issues = [ ex.Message ]
              implementation = "PurchasingSchemas/PurchaseSnapshot.schema.json (JsonSchema.Net)" }

[<RequireQualifiedAccess>]
module private PurchasingArtifactHashes =
    let private hashFile parts =
        let path = parts |> List.fold (fun current part -> Path.Combine(current, part)) (repoRoot ())

        if File.Exists path then
            File.ReadAllText path |> PurchasingDigest.sha256
        else
            "missing"

    let opaPolicy =
        lazy
            hashFile
                [ "Tmf921.IntentManagement.Api"
                  "PurchasingPolicies"
                  "purchasing.rego" ]

    let jsonSchema =
        lazy
            hashFile
                [ "Tmf921.IntentManagement.Api"
                  "PurchasingSchemas"
                  "PurchaseSnapshot.schema.json" ]

type IPurchasingSessionStore =
    abstract member Create: string option -> PurchasingSessionView
    abstract member TryGet: string -> PurchasingSessionView option
    abstract member ApplyMessage: string * string -> Result<PurchasingSessionView, PurchasingSessionError>
    abstract member Commit: string -> Result<PurchasingSessionView, PurchasingSessionError>
    abstract member Delete: string -> bool

type PurchasingSessionStore
    (
        clock: IPurchasingClock,
        policyEvaluator: IPurchasingPolicyEvaluator,
        proofChecker: IPurchasingProofChecker,
        eventParser: IPurchasingEventParser
    ) =
    let sessions = ConcurrentDictionary<string, PurchasingSessionEntry>()

    let now () = clock.UtcNow

    let normalizeMode (mode: string option) =
        match mode |> Option.map (fun value -> value.Trim().ToLowerInvariant()) with
        | Some "live" -> "live"
        | _ -> "guided"

    let createMessage
        (at: DateTimeOffset)
        (actor: string)
        (role: string)
        (kind: string)
        (text: string)
        : PurchasingMessage =
        { Id = "message-" + Guid.NewGuid().ToString("N")
          Actor = actor
          Role = role
          Kind = kind
          Text = text
          CreatedAt = at }

    let evidenceKind = function
        | Budget -> "budget"
        | Security -> "security"
        | Approval -> "approval"
        | Residency -> "residency"

    let attestationNode status reason dependsOn (value: PurchasingAttestation) =
        { Id = value.Id
          Kind = evidenceKind value.Kind
          Label = value.Label
          Status = status
          SubjectKey = value.SubjectKey
          Source = value.Source
          Reason = reason
          DependsOn = dependsOn
          ExpiresAt = Some value.ExpiresAt
          AmountCents = value.AmountCents
          Authority = value.Authority }

    let allocationNode status reason (allocation: PurchasingAllocation) =
        { Id = allocation.Id
          Kind = "allocation"
          Label = "Minimum-cost three-zone allocation"
          Status = status
          SubjectKey = PurchasingDigest.allocation allocation
          Source = "Verified exhaustive allocator"
          Reason = reason
          DependsOn = [ allocation.NeedDigest; allocation.InventoryDigest ]
          ExpiresAt = None
          AmountCents = None
          Authority = None }

    let quoteNode status reason (quote: PurchasingQuote) =
        { Id = quote.Id
          Kind = "quote"
          Label = "Allocation-derived term quote"
          Status = status
          SubjectKey = PurchasingDigest.quote quote
          Source = "Verified pricing computation"
          Reason = reason
          DependsOn = [ quote.NeedDigest; quote.InventoryDigest; quote.AllocationDigest ]
          ExpiresAt = None
          AmountCents = Some quote.TotalCents
          Authority = None }

    let currentNodes
        (statuses: Map<string, PurchasingEvidenceStatus>)
        (allocation: PurchasingAllocation)
        (quote: PurchasingQuote)
        (evidence: PurchasingEvidenceBundle)
        : PurchasingEvidenceNode list =
        let state id = statuses |> Map.tryFind id |> Option.defaultValue Active

        [ allocationNode (state allocation.Id) None allocation
          quoteNode (state quote.Id) None quote
          attestationNode
              (state evidence.Budget.Id)
              None
              [ PurchasingDigest.quote quote ]
              evidence.Budget
          attestationNode
              (state evidence.Security.Id)
              None
              [ evidence.Security.SubjectKey ]
              evidence.Security
          attestationNode
              (state evidence.Approval.Id)
              None
              [ PurchasingDigest.quote quote ]
              evidence.Approval
          match evidence.Residency with
          | Some residency ->
              attestationNode (state residency.Id) None [ allocation.Id ] residency
          | None -> () ]

    let invalidationReason kind =
        match kind with
        | "allocation" -> "The commercial need or inventory snapshot changed."
        | "quote" -> "The allocation, commercial need, or inventory snapshot changed."
        | "budget" -> "The cost center or exact quote changed."
        | "security" -> "The vendor, region, or workload changed."
        | "approval" -> "The quote or required approval tier changed."
        | "residency" -> "The allocated zones or regulated workload changed."
        | _ -> "The exact evidence subject changed."

    let reconcileEvidence
        (catalog: Map<string, PurchasingEvidenceNode>)
        (allocation: PurchasingAllocation)
        (quote: PurchasingQuote)
        (bundle: PurchasingEvidenceBundle)
        =
        let candidateIds =
            [ allocation.Id
              quote.Id
              bundle.Budget.Id
              bundle.Security.Id
              bundle.Approval.Id
              yield! bundle.Residency |> Option.map (fun value -> [ value.Id ]) |> Option.defaultValue [] ]
            |> Set.ofList

        let updatedOld =
            catalog
            |> Map.map (fun id node ->
                if candidateIds.Contains id then
                    { node with
                        Status = Reused
                        Reason = Some "Exact indexed inputs are unchanged; the witness is safely reused." }
                elif node.Status = Untrusted || node.Status = Consumed || node.Status = Invalidated then
                    node
                else
                    { node with
                        Status = Invalidated
                        Reason = Some(invalidationReason node.Kind) })

        let statuses =
            candidateIds
            |> Seq.map (fun id ->
                id,
                if catalog.ContainsKey id then Reused else Active)
            |> Map.ofSeq

        let nodes = currentNodes statuses allocation quote bundle
        let nextCatalog = nodes |> List.fold (fun acc node -> acc |> Map.add node.Id node) updatedOld
        let currentIds = nodes |> List.map _.Id
        nextCatalog, currentIds

    let reuseAttestation
        (now: DateTimeOffset)
        (expected: PurchasingAttestation)
        (previous: PurchasingAttestation option)
        : PurchasingAttestation =
        match previous with
        | Some prior when prior.SubjectKey = expected.SubjectKey && prior.ExpiresAt > now -> prior
        | _ -> expected

    let evidenceFor
        (now: DateTimeOffset)
        (context: PurchasingContext)
        (inventory: PurchasingInventorySnapshot)
        (quote: PurchasingQuote)
        (previous: PurchasingRevision option)
        : PurchasingEvidenceBundle =
        let expected = PurchasingAuthority.issueBundle now context inventory quote

        match previous with
        | None -> expected
        | Some prior ->
            { Budget = reuseAttestation now expected.Budget (Some prior.Evidence.Budget)
              Security = reuseAttestation now expected.Security (Some prior.Evidence.Security)
              Approval = reuseAttestation now expected.Approval (Some prior.Evidence.Approval)
              Residency =
                match expected.Residency with
                | None -> None
                | Some next -> Some(reuseAttestation now next prior.Evidence.Residency) }

    let addRevision
        (at: DateTimeOffset)
        (change: string)
        (context: PurchasingContext)
        (inventory: PurchasingInventorySnapshot)
        (state: PurchasingSessionState)
        =
        match PurchasingAllocator.allocate context.Commercial inventory with
        | None ->
            let assistant =
                createMessage
                    at
                    "purchasing-assistant"
                    "assistant"
                    "clarification"
                    "No allocation satisfies capacity, three-zone participation, and 20–50% concentration for that request."

            { state with
                UpdatedAt = at
                Messages = state.Messages @ [ assistant ] }
        | Some allocation ->
            match PurchasingPricing.createQuote context.Commercial inventory allocation with
            | Error message ->
                let assistant = createMessage at "purchasing-assistant" "assistant" "error" message

                { state with
                    UpdatedAt = at
                    Messages = state.Messages @ [ assistant ] }
            | Ok quote ->
                let previous = state.Revisions |> List.tryLast
                let evidence = evidenceFor at context inventory quote previous
                let proceduralFailures = PurchasingComposition.validate at context inventory allocation quote evidence
                let proofCheck =
                    try
                        proofChecker.Check
                            { EvaluatedAt = at
                              Context = context
                              Inventory = inventory
                              Allocation = allocation
                              Quote = quote
                              Evidence = evidence }
                    with ex ->
                        let issue = $"The F* purchasing proof checker failed: {ex.Message}"

                        { Accepted = false
                          GeneratedModule = ""
                          CheckerOutput = issue
                          CheckerVersion = "unavailable"
                          Issues = [ issue ]
                          ModuleHash = PurchasingDigest.sha256 issue
                          ModelHash = "unavailable" }

                let proofFailures =
                    if proofCheck.Accepted then
                        []
                    else
                        [ { Code = "FSTAR_PROOF_REJECTED"
                            Message =
                                proofCheck.Issues
                                |> List.tryHead
                                |> Option.defaultValue "The generated purchasing module did not type-check."
                            EvidenceKind = Some "proof" } ]

                let negotiationFailures =
                    PurchasingNegotiation.validateOffer state.Contract state.BuyerGoal context quote

                let failures = proceduralFailures @ proofFailures @ negotiationFailures
                let ready = List.isEmpty failures
                let buyerAccepted = List.isEmpty negotiationFailures
                let providerCommitment =
                    PurchasingNegotiation.commitment state.Contract inventory proofCheck.ModelHash
                let evidenceCatalog, evidenceIds = reconcileEvidence state.EvidenceCatalog allocation quote evidence

                let revision =
                    { Number = state.Revisions.Length + 1
                      Context = context
                      Inventory = inventory
                      Allocation = allocation
                      Quote = quote
                      Evidence = evidence
                      EvidenceIds = evidenceIds
                      Ready = ready
                      Failures = failures
                      ProofCheck = proofCheck
                      ProviderCommitment = providerCommitment
                      BuyerAccepted = buyerAccepted
                      CreatedAt = at
                      Change = change }

                let workload = PurchasingAuthority.workloadName context.Workload
                let providerText =
                    if proofCheck.Accepted && List.isEmpty proceduralFailures then
                        $"Bot A certifies offer {quote.Id} under public contract {state.Contract.Id}: {allocation.ZoneA}/{allocation.ZoneB}/{allocation.ZoneC} GPUs for {PurchasingSessionFormatting.money quote.TotalCents}. Private capacities and unit prices remain hidden behind commitment {providerCommitment.Id}."
                    else
                        $"Bot A cannot certify revision {revision.Number}. {revision.Failures.Head.Message}"

                let buyerText =
                    if revision.Ready then
                        $"Bot B accepts offer {quote.Id}: it supplies at least {state.BuyerGoal.MinimumAcceptableQuantity} GPUs, stays within the {PurchasingSessionFormatting.money state.BuyerGoal.MaximumTotalCents} delegated cap, and carries the required {workload} evidence. The exact settlement now awaits human-supervisor approval."
                    elif not (List.isEmpty negotiationFailures) then
                        $"Bot B rejects offer {quote.Id}. {negotiationFailures.Head.Message} It will counter with {state.BuyerGoal.MinimumAcceptableQuantity} GPUs."
                    else
                        $"Bot B cannot settle this offer because Bot A's certificate or business evidence failed. {revision.Failures.Head.Message}"

                let providerMessage =
                    createMessage at "provider-bot-a" "provider" "certified-offer" providerText

                let buyerMessage =
                    createMessage
                        at
                        "consumer-bot-b"
                        "consumer"
                        (if revision.Ready then "settled" else "counteroffer")
                        buyerText

                { state with
                    UpdatedAt = at
                    Messages = state.Messages @ [ providerMessage; buyerMessage ]
                    Revisions = state.Revisions @ [ revision ]
                    EvidenceCatalog = evidenceCatalog }

    let markBudgetConsumed orderId (state: PurchasingSessionState) =
        match state.Revisions |> List.tryLast with
        | None -> state.EvidenceCatalog
        | Some revision ->
            state.EvidenceCatalog
            |> Map.change revision.Evidence.Budget.Id (fun node ->
                node
                |> Option.map (fun current ->
                    { current with
                        Status = Consumed
                        Reason = Some $"Atomically consumed by issued order {orderId}." }))

    let makeOrder
        at
        (proof: PurchasingProofCheckResult)
        supervisorId
        (negotiated: PurchasingNegotiatedPayload) =
        let payload = negotiated.Ready
        let quoteDigest = PurchasingDigest.quote payload.Quote
        let allocationDigest = PurchasingDigest.allocation payload.Allocation
        let inventoryDigest = PurchasingDigest.inventory payload.Inventory
        let requestDigest = PurchasingDigest.need payload.Context.Commercial
        let orderId = "purchase-order-" + PurchasingDigest.short payload.CertificateDigest
        let hashes =
            [ { name = "fstar-model"; value = proof.ModelHash }
              { name = "generated-fstar"; value = proof.ModuleHash }
              { name = "opa-policy"; value = PurchasingArtifactHashes.opaPolicy.Value }
              { name = "json-schema"; value = PurchasingArtifactHashes.jsonSchema.Value }
              { name = "request"; value = requestDigest }
              { name = "inventory"; value = inventoryDigest }
              { name = "allocation"; value = allocationDigest }
              { name = "quote"; value = quoteDigest }
              { name = "public-contract"; value = PurchasingDigest.publicContract negotiated.Contract }
              { name = "buyer-goal"; value = PurchasingDigest.buyerGoal negotiated.BuyerGoal }
              { name = "provider-commitment"; value = negotiated.ProviderCommitment.Digest } ]

        { id = orderId
          issuedAt = at
          requestDigest = requestDigest
          inventoryDigest = inventoryDigest
          allocationDigest = allocationDigest
          quoteDigest = quoteDigest
          totalCents = payload.Quote.TotalCents
          totalDisplay = PurchasingSessionFormatting.money payload.Quote.TotalCents
          certificateDigest = payload.CertificateDigest
          agreementDigest = negotiated.AgreementDigest
          supervisorId = supervisorId
          attestationIds =
            [ payload.Evidence.Budget.Id
              payload.Evidence.Security.Id
              payload.Evidence.Approval.Id
              yield!
                  payload.Evidence.Residency
                  |> Option.map (fun value -> [ value.Id ])
                  |> Option.defaultValue [] ]
          checkerVersion = proof.CheckerVersion
          policyVersion = "purchasing-policy-v1"
          moduleHashes = hashes }

    let commitState at (state: PurchasingSessionState) =
        match state.IssuedOrder with
        | Some order -> Error(PurchaseAlreadyIssued order.id)
        | None ->
            match state.Revisions |> List.tryLast with
            | None ->
                Error(
                    PurchaseNotReady
                        [ { Code = "NO_PURCHASE_REQUEST"
                            Message = "Start the cloud purchase before confirming it."
                            EvidenceKind = None } ]
                )
            | Some revision ->
                if not revision.ProofCheck.Accepted then
                    Error(
                        PurchaseNotReady
                            [ { Code = "FSTAR_PROOF_REJECTED"
                                Message =
                                    revision.ProofCheck.Issues
                                    |> List.tryHead
                                    |> Option.defaultValue "The generated F* purchasing proof was not accepted."
                                EvidenceKind = Some "proof" } ]
                    )
                else
                    match
                        PurchasingComposition.tryComposeReady
                            at
                            revision.Context
                            revision.Inventory
                            revision.Allocation
                            revision.Quote
                            revision.Evidence
                    with
                    | Error failures -> Error(PurchaseNotReady failures)
                    | Ok ready ->
                        match
                            PurchasingNegotiation.trySettle
                                state.Contract
                                state.BuyerGoal
                                revision.ProviderCommitment
                                ready
                        with
                        | Error failures -> Error(PurchaseNotReady failures)
                        | Ok settlement ->
                            let authorized =
                                PurchasingNegotiation.authorize "human-supervisor" settlement

                            let supervisorId, negotiated =
                                PurchasingNegotiation.consumeAuthorized authorized

                            let order = makeOrder at revision.ProofCheck supervisorId negotiated
                            let assistant =
                                createMessage
                                    at
                                    "provider-bot-a"
                                    "provider"
                                    "issued"
                                    $"Human supervisor approved agreement {PurchasingDigest.short negotiated.AgreementDigest}. Bot A issued order {order.id}; budget reservation {revision.Evidence.Budget.Id} was consumed exactly once."

                            Ok
                                { state with
                                    UpdatedAt = at
                                    Messages = state.Messages @ [ assistant ]
                                    EvidenceCatalog = markBudgetConsumed order.id state
                                    IssuedOrder = Some order }

    let revisionCurrent state = state.Revisions |> List.tryLast

    let comparisonLanes at revision =
        let canonical = PurchasingPolicySnapshot.create at revision
        let failures =
            PurchasingComposition.validate
                at
                revision.Context
                revision.Inventory
                revision.Allocation
                revision.Quote
                revision.Evidence

        let proceduralAccepted = List.isEmpty failures && revision.BuyerAccepted
        let issues = failures |> List.map (fun failure -> failure.Code + ": " + failure.Message)

        let jsonSchema = PurchasingJsonSchema.evaluate canonical

        let procedural =
            { accepted = Some proceduralAccepted
              status = if proceduralAccepted then "accepted" else "rejected"
              summary = "F# recomputes allocation, TCO, and evidence predicates before returning a decision."
              issues = issues
              implementation = "procedural F# post-hoc validator" }

        let dependent =
            { accepted = Some revision.Ready
              status =
                if revision.Ready then "settled"
                elif revision.ProofCheck.Accepted then "provider-certified-buyer-rejected"
                else "rejected"
              summary =
                if revision.Ready then
                    "The generated F* module constructed Bot A's certified offer and Bot B's exact buyer_accepted_offer, yielding a settled_agreement."
                elif revision.ProofCheck.Accepted then
                    "Bot A's generated offer is proof-checked, but Bot B's dependent goal rejects it; no settled_agreement exists."
                else
                    "The generated F* module was rejected, so no provider-certified offer exists."
              issues = revision.Failures |> List.map (fun failure -> failure.Code + ": " + failure.Message)
              implementation = "online F* checker + provider_certified_offer + buyer_accepted_offer" }

        let opa =
            try
                policyEvaluator.Evaluate canonical
            with ex ->
                { accepted = None
                  status = "error"
                  summary = "The OPA/Rego comparison adapter failed."
                  issues = [ ex.Message ]
                  implementation = "OPA/Rego external adapter" }

        { jsonSchema = jsonSchema
          procedural = procedural
          opa = opa
          dependentTypes = dependent
          fStar = dependent }

    let nextActions (state: PurchasingSessionState) =
        match state.IssuedOrder, revisionCurrent state with
        | Some _, _ -> []
        | None, None ->
            [ { id = "start-100"
                label = "Bot B requests preferred 100 GPUs"
                message = "Bot B requests its preferred 100 H100 GPUs in us-east-1 for 12 months for regulated US healthcare data."
                kind = "request" } ]
        | None, Some revision when not revision.BuyerAccepted ->
            [ { id = "counter-80"
                label = "Bot B counters with 80 GPUs"
                message = "Bot B counters with its minimum acceptable 80 GPUs under the same public contract."
                kind = "counteroffer" } ]
        | None, Some _ ->
            [ { id = "supervisor-confirm"
                label = "Supervisor approves settlement"
                message = "Human supervisor approves the settled agreement and authorizes issuance."
                kind = "supervisor-authorization" }
              { id = "inventory-change"
                label = "Change private provider snapshot"
                message = "Use the new inventory capacity snapshot."
                kind = "amendment" } ]

    let toView (state: PurchasingSessionState) =
        let current = revisionCurrent state
        let currentRequest = current |> Option.map (fun revision -> PurchasingSessionFormatting.request revision.Context)
        let evidence =
            state.EvidenceCatalog
            |> Map.values
            |> Seq.sortBy (fun node -> node.Kind, node.Id)
            |> Seq.map PurchasingSessionFormatting.evidence
            |> Seq.toList

        let revisions =
            state.Revisions
            |> List.map (fun revision ->
                { revision = revision.Number
                  request = PurchasingSessionFormatting.request revision.Context
                  inventoryId = revision.Inventory.Id
                  allocationId = revision.Allocation.Id
                  quoteId = revision.Quote.Id
                  evidenceIds = revision.EvidenceIds
                  ready = revision.Ready
                  proofAccepted = revision.ProofCheck.Accepted
                  checkerVersion = revision.ProofCheck.CheckerVersion
                  proofModuleHash = revision.ProofCheck.ModuleHash
                  proofIssues = revision.ProofCheck.Issues
                  buyerAccepted = revision.BuyerAccepted
                  providerCommitment = PurchasingSessionFormatting.providerCommitment revision.ProviderCommitment
                  createdAt = revision.CreatedAt
                  change = revision.Change })

        let next = nextActions state

        let checkerOutput =
            match current with
            | None -> "Awaiting a commercial need; no checked construction has been attempted."
            | Some revision -> revision.ProofCheck.CheckerOutput

        let auditHashes =
            [ match current with
              | Some revision ->
                  { name = "fstar-model"; value = revision.ProofCheck.ModelHash }
                  { name = "generated-fstar"; value = revision.ProofCheck.ModuleHash }
                  { name = "opa-policy"; value = PurchasingArtifactHashes.opaPolicy.Value }
                  { name = "json-schema"; value = PurchasingArtifactHashes.jsonSchema.Value }
                  { name = "request"; value = PurchasingDigest.need revision.Context.Commercial }
                  { name = "inventory"; value = PurchasingDigest.inventory revision.Inventory }
                  { name = "allocation"; value = PurchasingDigest.allocation revision.Allocation }
                  { name = "quote"; value = PurchasingDigest.quote revision.Quote }
                  { name = "public-contract"; value = PurchasingDigest.publicContract state.Contract }
                  { name = "buyer-goal"; value = PurchasingDigest.buyerGoal state.BuyerGoal }
                  { name = "provider-commitment"; value = revision.ProviderCommitment.Digest }
              | None -> () ]

        { id = state.Id
          sessionId = state.Id
          revision = state.Revisions.Length
          mode = state.Mode
          stage =
            match state.IssuedOrder, current with
            | Some _, _ -> "issued"
            | None, Some revision when revision.Ready -> "settled-awaiting-supervisor"
            | None, Some revision when revision.ProofCheck.Accepted -> "buyer-counteroffer-required"
            | None, Some _ -> "provider-certificate-required"
            | None, None -> "contract-published"
          createdAt = state.CreatedAt
          updatedAt = state.UpdatedAt
          messages = state.Messages |> List.map PurchasingSessionFormatting.message
          transcript = state.Messages |> List.map PurchasingSessionFormatting.message
          publicContract = PurchasingSessionFormatting.publicContract state.Contract
          buyerGoal = PurchasingSessionFormatting.buyerGoal state.BuyerGoal
          providerCommitment =
            current
            |> Option.map (fun revision -> PurchasingSessionFormatting.providerCommitment revision.ProviderCommitment)
          currentRequest = currentRequest
          request = currentRequest
          inventory = current |> Option.map (fun revision -> PurchasingSessionFormatting.inventory revision.Inventory)
          allocation =
            current
            |> Option.map (fun revision ->
                PurchasingSessionFormatting.allocation revision.Inventory revision.Allocation)
          quote = current |> Option.map (fun revision -> PurchasingSessionFormatting.quote revision.Quote)
          revisions = revisions
          evidence = evidence
          evidenceGraph = evidence
          comparisons = current |> Option.map (comparisonLanes state.UpdatedAt)
          suggestions = next |> List.map _.message
          nextActions = next
          nextMissingObligation =
            match current with
            | Some revision when not revision.Ready ->
                revision.Failures |> List.tryHead |> Option.map _.Message
            | None -> Some "Provide the initial commercial need."
            | _ -> None
          ready = current |> Option.exists _.Ready
          issuedOrder = state.IssuedOrder
          audit =
            { generatedFStar =
                current
                |> Option.map (fun revision -> revision.ProofCheck.GeneratedModule)
                |> Option.defaultValue ""
              checkerOutput = checkerOutput
              checkerVersion =
                current
                |> Option.map (fun revision -> revision.ProofCheck.CheckerVersion)
                |> Option.defaultValue "F* checker not invoked"
              trustedComputingBase =
                [ "Bot A's private inventory and pricing snapshot behind its published commitment"
                  "mock budget, security, approval, and residency adapters"
                  "clock and attestation-expiry source"
                  "F* checker bridge, model/module hashes, and opaque host capability"
                  "human-supervisor identity at final authorization"
                  "atomic in-memory reservation consumer" ]
              hashes = auditHashes } }

    let applyEvent at event (state: PurchasingSessionState) =
        match state.IssuedOrder with
        | Some order ->
            let assistant =
                createMessage
                    at
                    "purchasing-assistant"
                    "assistant"
                    "already-issued"
                    $"Order {order.id} is already issued; its reservation cannot be consumed again."

            Ok
                { state with
                    UpdatedAt = at
                    Messages = state.Messages @ [ assistant ] }
        | None ->
            match event with
            | StartPurchase quantity ->
                Ok(addRevision at "Bot B initial proposal" (PurchasingCatalog.negotiationContext quantity) PurchasingCatalog.inventoryV1 state)
            | ChangeQuantity quantity ->
                let context, inventory =
                    match revisionCurrent state with
                    | Some current ->
                        { current.Context with
                            Commercial =
                                { current.Context.Commercial with
                                    Quantity = quantity } },
                        current.Inventory
                    | None -> PurchasingCatalog.negotiationContext quantity, PurchasingCatalog.inventoryV1

                Ok(addRevision at $"Quantity amended to {quantity}" context inventory state)
            | ChangeWorkloadToRegulated ->
                match revisionCurrent state with
                | None ->
                    let assistant =
                        createMessage
                            at
                            "purchasing-assistant"
                            "assistant"
                            "clarification"
                            "Start the GPU purchase before adding the regulated workload profile."

                    Ok
                        { state with
                            UpdatedAt = at
                            Messages = state.Messages @ [ assistant ] }
                | Some current ->
                    let context =
                        { current.Context with
                            Workload = RegulatedUsHealthcare
                            Profile = Regulated }

                    Ok(addRevision at "Workload changed to regulated US healthcare" context current.Inventory state)
            | ChangeInventory ->
                match revisionCurrent state with
                | None ->
                    let assistant =
                        createMessage
                            at
                            "purchasing-assistant"
                            "assistant"
                            "clarification"
                            "Start the GPU purchase before changing its inventory snapshot."

                    Ok
                        { state with
                            UpdatedAt = at
                            Messages = state.Messages @ [ assistant ] }
                | Some current ->
                    let nextInventory =
                        if current.Inventory.Version = 1 then PurchasingCatalog.inventoryV2 else PurchasingCatalog.inventoryV1

                    Ok(addRevision at $"Inventory changed to {nextInventory.Id}" current.Context nextInventory state)
            | (UntrustedApprovalClaim | UntrustedBudgetClaim) as claimEvent ->
                let isBudget = claimEvent = UntrustedBudgetClaim
                let claimKind = if isBudget then "budget-claim" else "approval-claim"
                let claimLabel = if isBudget then "Budget asserted in chat" else "Approval asserted in chat"
                let claimPrefix = if isBudget then "untrusted-budget-" else "untrusted-approval-"
                let authorityDescription = if isBudget then "budget reservation" else "approval witness"
                let claimId = claimPrefix + Guid.NewGuid().ToString("N")
                let claim =
                    { Id = claimId
                      Kind = claimKind
                      Label = claimLabel
                      Status = Untrusted
                      SubjectKey = PurchasingDigest.sha256 claimId
                      Source = "buyer chat"
                      Reason =
                        Some
                            $"Chat text is an untrusted claim and cannot construct an authoritative {authorityDescription}."
                      DependsOn = []
                      ExpiresAt = None
                      AmountCents = None
                      Authority = None }

                let assistant =
                    createMessage
                        at
                        "purchasing-assistant"
                        "assistant"
                        "untrusted-claim"
                        (if isBudget then
                             "I recorded that budget statement as an untrusted claim. Only the authoritative budget adapter can issue the indexed reservation."
                         else
                             "I recorded that approval statement as an untrusted claim. Only the authoritative approval adapter can issue the indexed approval witness.")

                Ok
                    { state with
                        UpdatedAt = at
                        Messages = state.Messages @ [ assistant ]
                        EvidenceCatalog = state.EvidenceCatalog |> Map.add claim.Id claim }
            | ConfirmIssue -> commitState at state
            | ClarificationRequired diagnostic ->
                let assistant =
                    createMessage
                        at
                        "purchasing-assistant"
                        "assistant"
                        "clarification"
                        (diagnostic
                         |> Option.defaultValue
                             "I could not map that message to the guided purchase. Use one of the suggested actions or state a GPU quantity, regulated workload, inventory change, or confirmation.")

                Ok
                    { state with
                        UpdatedAt = at
                        Messages = state.Messages @ [ assistant ] }

    new(clock, policyEvaluator, proofChecker) =
        PurchasingSessionStore(
            clock,
            policyEvaluator,
            proofChecker,
            PurchasingEventParser() :> IPurchasingEventParser
        )

    interface IPurchasingSessionStore with
        member _.Create mode =
            let at = now ()
            let id = Guid.NewGuid().ToString("N")
            let contract = PurchasingCatalog.publicContract
            let buyerGoal = PurchasingCatalog.buyerGoal
            let contractMessage =
                createMessage
                    at
                    "provider-bot-a"
                    "provider"
                    "public-contract"
                    $"Bot A publishes contract {contract.Id} v{contract.Version}: {contract.AssetSku} in {contract.Region}, {contract.MinimumQuantity}-{contract.MaximumQuantity} GPUs, exactly {contract.RequiredZoneCount} zones, {contract.MinimumZoneSharePercent}-{contract.MaximumZoneSharePercent}%% per zone. Exact capacities and unit prices are private and will be bound by a state commitment."

            let goalMessage =
                createMessage
                    at
                    "consumer-bot-b"
                    "consumer"
                    "typed-goal"
                    $"Bot B loads goal {buyerGoal.Id}: prefer {buyerGoal.PreferredQuantity} GPUs, accept at least {buyerGoal.MinimumAcceptableQuantity}, require {buyerGoal.Months} months and regulated US healthcare evidence, and never exceed {PurchasingSessionFormatting.money buyerGoal.MaximumTotalCents}."

            let state =
                { Id = id
                  Mode = normalizeMode mode
                  CreatedAt = at
                  UpdatedAt = at
                  Contract = contract
                  BuyerGoal = buyerGoal
                  Messages = [ contractMessage; goalMessage ]
                  Revisions = []
                  EvidenceCatalog = Map.empty
                  IssuedOrder = None }

            let entry = PurchasingSessionEntry state
            sessions[id] <- entry
            toView state

        member _.TryGet id =
            match sessions.TryGetValue id with
            | false, _ -> None
            | true, entry -> lock entry.Gate (fun () -> Some(toView entry.State))

        member _.ApplyMessage(id, text) =
            if String.IsNullOrWhiteSpace text then
                Error MessageRequired
            else
                match sessions.TryGetValue id with
                | false, _ -> Error(SessionNotFound id)
                | true, entry ->
                    lock entry.Gate (fun () ->
                        let at = now ()
                        let current = entry.State
                        let event =
                            eventParser.Parse(
                                current.Mode,
                                not current.Revisions.IsEmpty,
                                text
                            )

                        let actor, role, kind =
                            match event.Event with
                            | ConfirmIssue -> "human-supervisor", "supervisor", "authorization"
                            | _ -> "consumer-bot-b", "consumer", "proposal"

                        let userMessage = createMessage at actor role kind (text.Trim())
                        let withUser =
                            { current with
                                UpdatedAt = at
                                Messages = current.Messages @ [ userMessage ] }

                        match applyEvent at event.Event withUser with
                        | Error error -> Error error
                        | Ok updated ->
                            entry.State <- updated
                            Ok(toView updated))

        member _.Commit id =
            match sessions.TryGetValue id with
            | false, _ -> Error(SessionNotFound id)
            | true, entry ->
                lock entry.Gate (fun () ->
                    match commitState (now ()) entry.State with
                    | Error error -> Error error
                    | Ok updated ->
                        entry.State <- updated
                        Ok(toView updated))

        member _.Delete id = sessions.TryRemove id |> fst
