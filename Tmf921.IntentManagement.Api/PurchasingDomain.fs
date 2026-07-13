namespace Tmf921.IntentManagement.Api

open System
open System.Security.Cryptography
open System.Text

/// The immutable commercial projection used by allocation and pricing.
type PurchasingCommercialNeed =
    { AssetSku: string
      Region: string
      Quantity: int
      Months: int }

type PurchasingWorkload =
    | Confidential
    | RegulatedUsHealthcare

type PurchasingProfile =
    | Standard
    | Regulated

type PurchasingContext =
    { Commercial: PurchasingCommercialNeed
      CostCenter: string
      Workload: PurchasingWorkload
      Profile: PurchasingProfile }

type PurchasingZoneInventory =
    { Name: string
      Capacity: int
      PricePerGpuMonthCents: int64
      Permitted: bool }

type PurchasingInventorySnapshot =
    { Id: string
      Version: int
      Region: string
      Zones: PurchasingZoneInventory list }

type PurchasingAllocation =
    { Id: string
      NeedDigest: string
      InventoryDigest: string
      ZoneA: int
      ZoneB: int
      ZoneC: int
      MonthlyComputeCostCents: int64
      Feasible: bool
      Optimal: bool
      FeasibleAlternativeCount: int }

type PurchasingQuote =
    { Id: string
      Vendor: string
      NeedDigest: string
      InventoryDigest: string
      AllocationDigest: string
      ComputeTermCostCents: int64
      StorageTermCostCents: int64
      DiscountCents: int64
      TotalCents: int64
      DiscountBasisPoints: int
      Rounding: string }

type PurchasingAttestationKind =
    | Budget
    | Security
    | Approval
    | Residency

type PurchasingAttestation =
    { Id: string
      Kind: PurchasingAttestationKind
      SubjectKey: string
      Source: string
      Label: string
      ExpiresAt: DateTimeOffset
      AmountCents: int64 option
      Authority: string option }

type PurchasingEvidenceBundle =
    { Budget: PurchasingAttestation
      Security: PurchasingAttestation
      Approval: PurchasingAttestation
      Residency: PurchasingAttestation option }

type PurchasingReadinessFailure =
    { Code: string
      Message: string
      EvidenceKind: string option }

type PurchasingReadyPayload =
    { Context: PurchasingContext
      Inventory: PurchasingInventorySnapshot
      Allocation: PurchasingAllocation
      Quote: PurchasingQuote
      Evidence: PurchasingEvidenceBundle
      CertificateDigest: string }

/// Construction is private: callers can consume readiness but cannot forge it.
type CheckedPurchaseOrderReady = private CheckedPurchaseOrderReady of PurchasingReadyPayload

[<RequireQualifiedAccess>]
module PurchasingDigest =
    let sha256 (value: string) =
        value
        |> Encoding.UTF8.GetBytes
        |> SHA256.HashData
        |> Convert.ToHexString
        |> fun digest -> digest.ToLowerInvariant()

    let short (digest: string) = digest.Substring(0, min 16 digest.Length)

    let need (need: PurchasingCommercialNeed) =
        $"sku={need.AssetSku}|region={need.Region}|quantity={need.Quantity}|months={need.Months}"
        |> sha256

    let inventory (inventory: PurchasingInventorySnapshot) =
        let zones =
            inventory.Zones
            |> List.map (fun zone ->
                $"{zone.Name}:{zone.Capacity}:{zone.PricePerGpuMonthCents}:{zone.Permitted}")
            |> String.concat ";"

        $"id={inventory.Id}|version={inventory.Version}|region={inventory.Region}|zones={zones}"
        |> sha256

    let allocation (allocation: PurchasingAllocation) =
        $"need={allocation.NeedDigest}|inventory={allocation.InventoryDigest}|a={allocation.ZoneA}|b={allocation.ZoneB}|c={allocation.ZoneC}|monthly={allocation.MonthlyComputeCostCents}"
        |> sha256

    let quote (quote: PurchasingQuote) =
        $"need={quote.NeedDigest}|inventory={quote.InventoryDigest}|allocation={quote.AllocationDigest}|compute={quote.ComputeTermCostCents}|storage={quote.StorageTermCostCents}|discount={quote.DiscountCents}|total={quote.TotalCents}|bps={quote.DiscountBasisPoints}"
        |> sha256

    let securitySubject vendor region workload =
        $"vendor={vendor}|region={region}|workload={workload}" |> sha256

    let budgetSubject costCenter quoteDigest =
        $"costCenter={costCenter}|quote={quoteDigest}" |> sha256

    let approvalSubject costCenter quoteDigest requiredAuthority =
        $"costCenter={costCenter}|quote={quoteDigest}|authority={requiredAuthority}" |> sha256

    let residencySubject (zones: string list) workload =
        let zoneText = zones |> List.sort |> String.concat ","
        $"zones={zoneText}|workload={workload}" |> sha256

[<RequireQualifiedAccess>]
module PurchasingCatalog =
    [<Literal>]
    let Vendor = "Nimbus Compute"

    [<Literal>]
    let AssetSku = "H100"

    [<Literal>]
    let Region = "us-east-1"

    [<Literal>]
    let CostCenter = "AI-42"

    let inventoryV1 =
        { Id = "inventory-us-east-1-v1"
          Version = 1
          Region = Region
          Zones =
            [ { Name = "us-east-1a"
                Capacity = 40
                PricePerGpuMonthCents = 92_000L
                Permitted = true }
              { Name = "us-east-1b"
                Capacity = 50
                PricePerGpuMonthCents = 90_000L
                Permitted = true }
              { Name = "us-east-1c"
                Capacity = 30
                PricePerGpuMonthCents = 88_000L
                Permitted = true } ] }

    /// A second immutable snapshot used to demonstrate allocation invalidation.
    let inventoryV2 =
        { Id = "inventory-us-east-1-v2"
          Version = 2
          Region = Region
          Zones =
            [ { Name = "us-east-1a"
                Capacity = 50
                PricePerGpuMonthCents = 92_000L
                Permitted = true }
              { Name = "us-east-1b"
                Capacity = 50
                PricePerGpuMonthCents = 90_000L
                Permitted = true }
              { Name = "us-east-1c"
                Capacity = 20
                PricePerGpuMonthCents = 88_000L
                Permitted = true } ] }

    let initialContext quantity =
        { Commercial =
            { AssetSku = AssetSku
              Region = Region
              Quantity = quantity
              Months = 12 }
          CostCenter = CostCenter
          Workload = Confidential
          Profile = Standard }

[<RequireQualifiedAccess>]
module PurchasingAllocator =
    let private exactZones (inventory: PurchasingInventorySnapshot) =
        match inventory.Zones with
        | [ zoneA; zoneB; zoneC ] -> Some(zoneA, zoneB, zoneC)
        | _ -> None

    let monthlyComputeCost (inventory: PurchasingInventorySnapshot) zoneA zoneB zoneC =
        match exactZones inventory with
        | Some(a, b, c) ->
            int64 zoneA * a.PricePerGpuMonthCents
            + int64 zoneB * b.PricePerGpuMonthCents
            + int64 zoneC * c.PricePerGpuMonthCents
        | None -> Int64.MaxValue

    let isFeasibleCounts (need: PurchasingCommercialNeed) (inventory: PurchasingInventorySnapshot) zoneA zoneB zoneC =
        match exactZones inventory with
        | None -> false
        | Some(a, b, c) ->
            let quantities = [ zoneA, a; zoneB, b; zoneC, c ]

            need.Quantity > 0
            && need.Months > 0
            && need.Region = inventory.Region
            && quantities
               |> List.forall (fun (quantity, zone) ->
                   quantity > 0
                   && quantity <= zone.Capacity
                   && zone.Permitted
                   && zone.Name.StartsWith(need.Region, StringComparison.Ordinal))
            && zoneA + zoneB + zoneC = need.Quantity
            && quantities
               |> List.forall (fun (quantity, _) ->
                   5 * quantity >= need.Quantity
                   && 2 * quantity <= need.Quantity)

    let feasiblePlans (need: PurchasingCommercialNeed) (inventory: PurchasingInventorySnapshot) =
        match exactZones inventory with
        | None -> []
        | Some(a, b, _) ->
            [ for zoneA in 0 .. a.Capacity do
                  for zoneB in 0 .. b.Capacity do
                      let zoneC = need.Quantity - zoneA - zoneB

                      if isFeasibleCounts need inventory zoneA zoneB zoneC then
                          yield
                              zoneA,
                              zoneB,
                              zoneC,
                              monthlyComputeCost inventory zoneA zoneB zoneC ]

    let isFeasible (need: PurchasingCommercialNeed) (inventory: PurchasingInventorySnapshot) (allocation: PurchasingAllocation) =
        allocation.NeedDigest = PurchasingDigest.need need
        && allocation.InventoryDigest = PurchasingDigest.inventory inventory
        && isFeasibleCounts need inventory allocation.ZoneA allocation.ZoneB allocation.ZoneC
        && allocation.MonthlyComputeCostCents =
           monthlyComputeCost inventory allocation.ZoneA allocation.ZoneB allocation.ZoneC

    let isOptimal (need: PurchasingCommercialNeed) (inventory: PurchasingInventorySnapshot) (allocation: PurchasingAllocation) =
        isFeasible need inventory allocation
        && feasiblePlans need inventory
           |> List.forall (fun (_, _, _, cost) -> allocation.MonthlyComputeCostCents <= cost)

    /// Exhaustively enumerates the bounded domain and returns a minimum-cost plan.
    let allocate (need: PurchasingCommercialNeed) (inventory: PurchasingInventorySnapshot) =
        let plans = feasiblePlans need inventory

        plans
        |> List.sortBy (fun (zoneA, zoneB, zoneC, cost) -> cost, zoneA, zoneB, zoneC)
        |> List.tryHead
        |> Option.map (fun (zoneA, zoneB, zoneC, cost) ->
            let needDigest = PurchasingDigest.need need
            let inventoryDigest = PurchasingDigest.inventory inventory
            let idSeed = $"{needDigest}|{inventoryDigest}|{zoneA}|{zoneB}|{zoneC}|{cost}"

            { Id = "allocation-" + (idSeed |> PurchasingDigest.sha256 |> PurchasingDigest.short)
              NeedDigest = needDigest
              InventoryDigest = inventoryDigest
              ZoneA = zoneA
              ZoneB = zoneB
              ZoneC = zoneC
              MonthlyComputeCostCents = cost
              Feasible = true
              Optimal = true
              FeasibleAlternativeCount = plans.Length })

[<RequireQualifiedAccess>]
module PurchasingPricing =
    [<Literal>]
    let StoragePerGpuMonthCents = 1_000L

    [<Literal>]
    let EligibleDiscountBasisPoints = 1_000

    let createQuote
        (need: PurchasingCommercialNeed)
        (inventory: PurchasingInventorySnapshot)
        (allocation: PurchasingAllocation)
        =
        if not (PurchasingAllocator.isOptimal need inventory allocation) then
            Error "Allocation must be feasible, optimal, and bound to the exact need and inventory snapshot."
        else
            let computeTermCost = int64 need.Months * allocation.MonthlyComputeCostCents
            let storageTermCost = int64 need.Months * int64 need.Quantity * StoragePerGpuMonthCents

            let discountBasisPoints =
                if need.Quantity >= 50 && need.Months >= 12 then
                    EligibleDiscountBasisPoints
                else
                    0

            // Integer division explicitly implements floor-to-cent rounding.
            let discount = computeTermCost * int64 discountBasisPoints / 10_000L
            let total = computeTermCost + storageTermCost - discount
            let needDigest = PurchasingDigest.need need
            let inventoryDigest = PurchasingDigest.inventory inventory
            let allocationDigest = PurchasingDigest.allocation allocation
            let idSeed = $"{needDigest}|{inventoryDigest}|{allocationDigest}|{total}"

            Ok
                { Id = "quote-" + (idSeed |> PurchasingDigest.sha256 |> PurchasingDigest.short)
                  Vendor = PurchasingCatalog.Vendor
                  NeedDigest = needDigest
                  InventoryDigest = inventoryDigest
                  AllocationDigest = allocationDigest
                  ComputeTermCostCents = computeTermCost
                  StorageTermCostCents = storageTermCost
                  DiscountCents = discount
                  TotalCents = total
                  DiscountBasisPoints = discountBasisPoints
                  Rounding = "floor-to-cent" }

    let isExact
        (need: PurchasingCommercialNeed)
        (inventory: PurchasingInventorySnapshot)
        (allocation: PurchasingAllocation)
        (quote: PurchasingQuote)
        =
        match createQuote need inventory allocation with
        | Ok expected -> expected = quote
        | Error _ -> false

[<RequireQualifiedAccess>]
module PurchasingAuthority =
    let workloadName = function
        | Confidential -> "confidential"
        | RegulatedUsHealthcare -> "regulated-us-healthcare"

    let profileName = function
        | Standard -> "standard"
        | Regulated -> "regulated"

    let requiredApprovalAuthority (quote: PurchasingQuote) =
        if quote.TotalCents <= 10_000_000L then
            "manager"
        elif quote.TotalCents <= 90_000_000L then
            "director+finance"
        else
            "vp+finance"

    let securitySubject (context: PurchasingContext) (quote: PurchasingQuote) =
        PurchasingDigest.securitySubject
            quote.Vendor
            context.Commercial.Region
            (workloadName context.Workload)

    let budgetSubject (context: PurchasingContext) (quote: PurchasingQuote) =
        PurchasingDigest.budgetSubject context.CostCenter (PurchasingDigest.quote quote)

    let approvalSubject (context: PurchasingContext) (quote: PurchasingQuote) =
        PurchasingDigest.approvalSubject
            context.CostCenter
            (PurchasingDigest.quote quote)
            (requiredApprovalAuthority quote)

    let residencySubject (context: PurchasingContext) (inventory: PurchasingInventorySnapshot) =
        PurchasingDigest.residencySubject
            (inventory.Zones |> List.map _.Name)
            (workloadName context.Workload)

    let private attestation
        (kind: PurchasingAttestationKind)
        (prefix: string)
        (subject: string)
        (source: string)
        (label: string)
        (expires: DateTimeOffset)
        (amount: int64 option)
        (authority: string option)
        : PurchasingAttestation =
        { Id = prefix + "-" + PurchasingDigest.short subject
          Kind = kind
          SubjectKey = subject
          Source = source
          Label = label
          ExpiresAt = expires
          AmountCents = amount
          Authority = authority }

    let issueBudget (now: DateTimeOffset) (context: PurchasingContext) (quote: PurchasingQuote) =
        let amount = if context.Commercial.Quantity <= 80 then 80_000_000L else 100_000_000L
        let subject = budgetSubject context quote

        attestation
            Budget
            "budget"
            subject
            "Mock Budget Service"
            $"{context.CostCenter} reservation"
            (now.AddHours(2.0))
            (Some amount)
            None

    let issueSecurity (now: DateTimeOffset) (context: PurchasingContext) (quote: PurchasingQuote) =
        let subject = securitySubject context quote

        attestation
            Security
            "security"
            subject
            "Mock Security Service"
            $"{workloadName context.Workload} workload clearance"
            (now.AddHours(4.0))
            None
            None

    let issueApproval (now: DateTimeOffset) (context: PurchasingContext) (quote: PurchasingQuote) =
        let authority = requiredApprovalAuthority quote
        let subject = approvalSubject context quote

        attestation
            Approval
            "approval"
            subject
            "Mock Approval Service"
            $"{authority} approval"
            (now.AddHours(4.0))
            None
            (Some authority)

    let issueResidency
        (now: DateTimeOffset)
        (context: PurchasingContext)
        (inventory: PurchasingInventorySnapshot)
        =
        let subject = residencySubject context inventory

        attestation
            Residency
            "residency"
            subject
            "Mock Residency Service"
            "US healthcare data residency"
            (now.AddHours(4.0))
            None
            None

    let issueBundle
        (now: DateTimeOffset)
        (context: PurchasingContext)
        (inventory: PurchasingInventorySnapshot)
        (quote: PurchasingQuote)
        : PurchasingEvidenceBundle =
        { Budget = issueBudget now context quote
          Security = issueSecurity now context quote
          Approval = issueApproval now context quote
          Residency =
            match context.Profile with
            | Standard -> None
            | Regulated -> Some(issueResidency now context inventory) }

[<RequireQualifiedAccess>]
module PurchasingComposition =
    let private failure code message evidenceKind =
        { Code = code
          Message = message
          EvidenceKind = evidenceKind }

    let validate
        now
        (context: PurchasingContext)
        (inventory: PurchasingInventorySnapshot)
        (allocation: PurchasingAllocation)
        (quote: PurchasingQuote)
        (evidence: PurchasingEvidenceBundle)
        =
        [ if not (PurchasingAllocator.isOptimal context.Commercial inventory allocation) then
              failure
                  "ALLOCATION_NOT_CERTIFIED"
                  "The allocation is not a feasible minimum-cost plan for the exact request and inventory snapshot."
                  (Some "allocation")

          if not (PurchasingPricing.isExact context.Commercial inventory allocation quote) then
              failure
                  "QUOTE_NOT_DERIVED"
                  "The quote is not exactly derived from the certified allocation."
                  (Some "quote")

          let quoteDigest = PurchasingDigest.quote quote

          if evidence.Budget.SubjectKey <> PurchasingAuthority.budgetSubject context quote then
              failure "STALE_BUDGET" "The reservation is bound to another cost center or quote." (Some "budget")

          if evidence.Budget.ExpiresAt <= now then
              failure "EXPIRED_BUDGET" "The budget reservation has expired." (Some "budget")

          if evidence.Budget.AmountCents |> Option.defaultValue 0L < quote.TotalCents then
              failure "INSUFFICIENT_BUDGET" "The reservation does not cover the exact quote total." (Some "budget")

          if evidence.Security.SubjectKey <> PurchasingAuthority.securitySubject context quote then
              failure
                  "STALE_SECURITY"
                  "The security clearance is bound to another vendor, region, or workload."
                  (Some "security")

          if evidence.Security.ExpiresAt <= now then
              failure "EXPIRED_SECURITY" "The security clearance has expired." (Some "security")

          let requiredAuthority = PurchasingAuthority.requiredApprovalAuthority quote

          if evidence.Approval.SubjectKey <> PurchasingAuthority.approvalSubject context quote then
              failure "STALE_APPROVAL" "The approval is bound to another quote or authority tier." (Some "approval")

          if evidence.Approval.Authority <> Some requiredAuthority then
              failure "INSUFFICIENT_APPROVAL" "The approval authority is below the required tier." (Some "approval")

          if evidence.Approval.ExpiresAt <= now then
              failure "EXPIRED_APPROVAL" "The approval has expired." (Some "approval")

          match context.Profile, evidence.Residency with
          | Regulated, None ->
              failure
                  "MISSING_RESIDENCY"
                  "Regulated US healthcare workloads require a residency attestation."
                  (Some "residency")
          | Regulated, Some residency ->
              if residency.SubjectKey <> PurchasingAuthority.residencySubject context inventory then
                  failure
                      "STALE_RESIDENCY"
                      "The residency attestation is bound to another workload or allocation-zone set."
                      (Some "residency")

              if residency.ExpiresAt <= now then
                  failure "EXPIRED_RESIDENCY" "The residency attestation has expired." (Some "residency")
          | Standard, _ -> () ]

    let tryComposeReady now context inventory allocation quote evidence =
        let failures = validate now context inventory allocation quote evidence

        if List.isEmpty failures then
            let certificateDigest =
                [ PurchasingDigest.need context.Commercial
                  PurchasingDigest.inventory inventory
                  PurchasingDigest.allocation allocation
                  PurchasingDigest.quote quote
                  evidence.Budget.SubjectKey
                  evidence.Security.SubjectKey
                  evidence.Approval.SubjectKey
                  evidence.Residency |> Option.map _.SubjectKey |> Option.defaultValue "standard" ]
                |> String.concat "|"
                |> PurchasingDigest.sha256

            Ok(
                CheckedPurchaseOrderReady
                    { Context = context
                      Inventory = inventory
                      Allocation = allocation
                      Quote = quote
                      Evidence = evidence
                      CertificateDigest = certificateDigest }
            )
        else
            Error failures

    let consume (CheckedPurchaseOrderReady payload) = payload
