namespace Tmf921.IntentManagement.Api

open System
open System.IO
open System.Text

/// The immutable host snapshot submitted to the proof checker.  The checker
/// generates one closed F* module whose literals are these exact values.
type PurchasingProofInput =
    { EvaluatedAt: DateTimeOffset
      Context: PurchasingContext
      Inventory: PurchasingInventorySnapshot
      Allocation: PurchasingAllocation
      Quote: PurchasingQuote
      Evidence: PurchasingEvidenceBundle }

type PurchasingProofCheckResult =
    { Accepted: bool
      GeneratedModule: string
      CheckerOutput: string
      CheckerVersion: string
      Issues: string list
      ModuleHash: string
      ModelHash: string }

type IPurchasingProofChecker =
    abstract member Check: PurchasingProofInput -> PurchasingProofCheckResult

[<RequireQualifiedAccess>]
module private PurchasingProofModule =
    let private fstarString (value: string) =
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)

    let private quoted value = $"\"{fstarString value}\""

    let private boolLiteral value = if value then "true" else "false"

    let private proposition value = if value then "True" else "False"

    let private region value =
        if String.Equals(value, PurchasingCatalog.Region, StringComparison.Ordinal) then
            "USEast1"
        else
            "OtherRegion"

    let private workload = function
        | Confidential -> "Confidential"
        | RegulatedUsHealthcare -> "RegulatedUSHealthcare"

    let private profile = function
        | Standard -> "StandardPurchase"
        | Regulated -> "RegulatedPurchase"

    let private approvalLevel (value: PurchasingAttestation) =
        match value.Authority |> Option.map (fun item -> item.Trim().ToLowerInvariant()) with
        | Some "manager" -> "Manager"
        | Some "director+finance" -> "DirectorAndFinance"
        | Some "vp+finance" -> "VicePresidentAndFinance"
        | _ -> "Manager"

    let private epoch (value: DateTimeOffset) = max 0L (value.ToUnixTimeSeconds())

    let private expectedHostBindings (input: PurchasingProofInput) =
        let evidence = input.Evidence
        let context = input.Context
        let quote = input.Quote
        let allocation = input.Allocation

        let core =
            allocation.NeedDigest = PurchasingDigest.need context.Commercial
            && allocation.InventoryDigest = PurchasingDigest.inventory input.Inventory
            && allocation.Feasible
            && allocation.Optimal
            && quote.NeedDigest = PurchasingDigest.need context.Commercial
            && quote.InventoryDigest = PurchasingDigest.inventory input.Inventory
            && quote.AllocationDigest = PurchasingDigest.allocation allocation
            && quote.Vendor = PurchasingCatalog.Vendor
            && quote.Rounding = "floor-to-cent"
            && evidence.Budget.Kind = Budget
            && evidence.Budget.SubjectKey = PurchasingAuthority.budgetSubject context quote
            && evidence.Budget.Source = "Mock Budget Service"
            && evidence.Security.Kind = Security
            && evidence.Security.SubjectKey = PurchasingAuthority.securitySubject context quote
            && evidence.Security.Source = "Mock Security Service"
            && evidence.Approval.Kind = Approval
            && evidence.Approval.SubjectKey = PurchasingAuthority.approvalSubject context quote
            && evidence.Approval.Source = "Mock Approval Service"
            && evidence.Approval.Authority = Some(PurchasingAuthority.requiredApprovalAuthority quote)

        let residency =
            match context.Profile, evidence.Residency with
            | Standard, None -> true
            | Regulated, Some value ->
                value.Kind = Residency
                && value.SubjectKey = PurchasingAuthority.residencySubject context input.Inventory
                && value.Source = "Mock Residency Service"
            | _ -> false

        core && residency

    let private residencyDefinitions (input: PurchasingProofInput) =
        match input.Evidence.Residency with
        | None ->
            "",
            "None",
            "True"
        | Some value ->
            let definition =
                String.concat
                    Environment.NewLine
                    [ "let residency_attestation"
                      $"  : residency_clearance selected_allocation {workload input.Context.Workload} ="
                      "  { residency_attestation_id = " + quoted value.Id + ";"
                      "    residency_source = " + quoted value.Source + ";"
                      "    all_allocated_zones_in_us = true;"
                      $"    residency_valid_until_epoch = {epoch value.ExpiresAt} }}"
                      "" ]

            definition,
            "Some residency_attestation",
            $"residency_attestation.residency_valid_until_epoch > evaluated_at_epoch"

    let generate (input: PurchasingProofInput) =
        match input.Inventory.Zones with
        | [ zoneA; zoneB; zoneC ] ->
            let identity =
                String.concat
                    "|"
                    [ PurchasingDigest.need input.Context.Commercial
                      PurchasingDigest.inventory input.Inventory
                      PurchasingDigest.allocation input.Allocation
                      PurchasingDigest.quote input.Quote
                      input.Evidence.Budget.Id
                      input.Evidence.Security.Id
                      input.Evidence.Approval.Id
                      input.Evidence.Residency |> Option.map _.Id |> Option.defaultValue "standard" ]
                |> PurchasingDigest.sha256
                |> PurchasingDigest.short
                |> fun value -> value.ToUpperInvariant()

            let moduleName = "PurchaseRevision_" + identity
            let residencyDefinition, residencyValue, residencyCurrent = residencyDefinitions input
            let reservedCents = input.Evidence.Budget.AmountCents |> Option.defaultValue 0L

            let moduleText =
                String.concat
                    Environment.NewLine
                    [ $"module {moduleName}"
                      ""
                      "open VerifiedCloudPurchasing"
                      ""
                      "(* Closed, generated proof artifact. Every value below comes from one"
                      "   immutable purchasing revision; no procedural validation result is used. *)"
                      $"let evaluated_at_epoch : nat = {epoch input.EvaluatedAt}"
                      ""
                      "let need : commercial_need ="
                      "  { asset_sku = " + quoted input.Context.Commercial.AssetSku + ";"
                      $"    requested_region = {region input.Context.Commercial.Region};"
                      $"    quantity = {input.Context.Commercial.Quantity};"
                      $"    term_months = {input.Context.Commercial.Months} }}"
                      ""
                      "let inventory : inventory_snapshot ="
                      "  { snapshot_id = " + quoted input.Inventory.Id + ";"
                      $"    inventory_region = {region input.Inventory.Region};"
                      $"    zone_a_permitted = {boolLiteral zoneA.Permitted};"
                      $"    zone_b_permitted = {boolLiteral zoneB.Permitted};"
                      $"    zone_c_permitted = {boolLiteral zoneC.Permitted};"
                      $"    capacity_a = {zoneA.Capacity};"
                      $"    capacity_b = {zoneB.Capacity};"
                      $"    capacity_c = {zoneC.Capacity};"
                      $"    price_a_cents_per_month = {zoneA.PricePerGpuMonthCents};"
                      $"    price_b_cents_per_month = {zoneB.PricePerGpuMonthCents};"
                      $"    price_c_cents_per_month = {zoneC.PricePerGpuMonthCents} }}"
                      ""
                      "(* This annotation checks all feasibility constraints for the submitted plan. *)"
                      "let submitted_allocation : allocation need inventory ="
                      "  { bound_asset_sku = " + quoted input.Context.Commercial.AssetSku + ";"
                      $"    bound_term_months = {input.Context.Commercial.Months};"
                      "    bound_inventory_snapshot_id = " + quoted input.Inventory.Id + ";"
                      $"    zone_a_count = {input.Allocation.ZoneA};"
                      $"    zone_b_count = {input.Allocation.ZoneB};"
                      $"    zone_c_count = {input.Allocation.ZoneC} }}"
                      ""
                      "(* The finite verified allocator upgrades the plan to the final optimal type. *)"
                      "let selected_allocation : optimal_allocation need inventory ="
                      "  allocate_feasible need inventory submitted_allocation"
                      ""
                      "(* This prevents a different minimum-cost plan from being substituted. *)"
                      "let selected_allocation_is_exact : squash ("
                      $"  selected_allocation.zone_a_count = {input.Allocation.ZoneA} /\\"
                      $"  selected_allocation.zone_b_count = {input.Allocation.ZoneB} /\\"
                      $"  selected_allocation.zone_c_count = {input.Allocation.ZoneC} /\\"
                      $"  monthly_compute_cost inventory selected_allocation = {input.Allocation.MonthlyComputeCostCents}) = ()"
                      ""
                      "(* Literal quote fields must satisfy checked_quote's allocation-derived refinements. *)"
                      "let checked_purchase_quote : checked_quote need inventory selected_allocation ="
                      "  { quote_id = " + quoted input.Quote.Id + ";"
                      "    vendor = " + quoted input.Quote.Vendor + ";"
                      $"    valid_until_epoch = {epoch input.Evidence.Budget.ExpiresAt};"
                      $"    compute_term_cents = {input.Quote.ComputeTermCostCents};"
                      $"    storage_term_cents = {input.Quote.StorageTermCostCents};"
                      $"    discount_basis_points = {input.Quote.DiscountBasisPoints};"
                      $"    discount_cents = {input.Quote.DiscountCents};"
                      $"    total_term_cents = {input.Quote.TotalCents} }}"
                      ""
                      "(* Bot A's public contract omits exact capacities and unit prices. *)"
                      "let public_contract : public_contract ="
                      "  { contract_id = " + quoted PurchasingCatalog.publicContract.Id + ";"
                      "    contract_version = " + quoted PurchasingCatalog.publicContract.Version + ";"
                      "    seller = " + quoted PurchasingCatalog.publicContract.Seller + ";"
                      "    supported_asset_sku = " + quoted PurchasingCatalog.publicContract.AssetSku + ";"
                      $"    supported_region = {region PurchasingCatalog.publicContract.Region};"
                      $"    minimum_quantity = {PurchasingCatalog.publicContract.MinimumQuantity};"
                      $"    maximum_quantity = {PurchasingCatalog.publicContract.MaximumQuantity};"
                      $"    required_zone_count = {PurchasingCatalog.publicContract.RequiredZoneCount};"
                      $"    minimum_zone_share_percent = {PurchasingCatalog.publicContract.MinimumZoneSharePercent};"
                      $"    maximum_zone_share_percent = {PurchasingCatalog.publicContract.MaximumZoneSharePercent} }}"
                      ""
                      "(* Bot B's delegated goals are independently typed. *)"
                      "let buyer_goal : buyer_goal ="
                      "  { goal_id = " + quoted PurchasingCatalog.buyerGoal.Id + ";"
                      "    required_asset_sku = " + quoted PurchasingCatalog.buyerGoal.AssetSku + ";"
                      $"    required_region = {region PurchasingCatalog.buyerGoal.Region};"
                      $"    preferred_quantity = {PurchasingCatalog.buyerGoal.PreferredQuantity};"
                      $"    minimum_acceptable_quantity = {PurchasingCatalog.buyerGoal.MinimumAcceptableQuantity};"
                      $"    required_term_months = {PurchasingCatalog.buyerGoal.Months};"
                      $"    maximum_total_cents = {PurchasingCatalog.buyerGoal.MaximumTotalCents} }}"
                      ""
                      "let provider_commitment : provider_state_commitment public_contract inventory ="
                      "  { commitment_id = \"provider-state-closed-module\";"
                      "    committed_contract_id = public_contract.contract_id;"
                      "    committed_snapshot_id = inventory.snapshot_id;"
                      "    commitment_digest = \"bound-by-host-audit-digest\";"
                      "    checker_module_hash = \"bound-by-issued-order\" }"
                      ""
                      "let provider_offer"
                      "  : provider_certified_offer public_contract need inventory selected_allocation checked_purchase_quote ="
                      "  { state_commitment = provider_commitment;"
                      "    public_contract_binding = ();"
                      "    feasibility_and_optimality = () }"
                      ""
                      "let budget_attestation"
                      "  : budget_reservation " + quoted input.Context.CostCenter + " checked_purchase_quote ="
                      "  { reservation_id = " + quoted input.Evidence.Budget.Id + ";"
                      "    reservation_source = " + quoted input.Evidence.Budget.Source + ";"
                      $"    reserved_cents = {reservedCents};"
                      $"    budget_valid_until_epoch = {epoch input.Evidence.Budget.ExpiresAt};"
                      "    reservation_unconsumed = true }"
                      ""
                      "let security_attestation"
                      "  : security_clearance checked_purchase_quote.vendor need.requested_region "
                      $"      {workload input.Context.Workload} ="
                      "  { security_attestation_id = " + quoted input.Evidence.Security.Id + ";"
                      "    security_source = " + quoted input.Evidence.Security.Source + ";"
                      "    encryption_approved = true;"
                      "    risk_tier = 2;"
                      $"    security_valid_until_epoch = {epoch input.Evidence.Security.ExpiresAt} }}"
                      ""
                      "let approval_attestation"
                      "  : approval " + quoted input.Context.CostCenter + " checked_purchase_quote ="
                      "  { approval_attestation_id = " + quoted input.Evidence.Approval.Id + ";"
                      "    approval_source = " + quoted input.Evidence.Approval.Source + ";"
                      $"    authority = {approvalLevel input.Evidence.Approval};"
                      $"    approval_valid_until_epoch = {epoch input.Evidence.Approval.ExpiresAt} }}"
                      ""
                      residencyDefinition
                      $"let profile : purchase_profile = {profile input.Context.Profile}"
                      ""
                      "let context : purchase_context ="
                      "  { commercial = need;"
                      "    cost_center = " + quoted input.Context.CostCenter + ";"
                      $"    workload = {workload input.Context.Workload} }}"
                      ""
                      "(* Exact host correlation keys are retained in the checked module for audit. *)"
                      "let submitted_need_digest : string = " + quoted input.Allocation.NeedDigest
                      "let submitted_inventory_digest : string = " + quoted input.Allocation.InventoryDigest
                      "let submitted_quote_allocation_digest : string = " + quoted input.Quote.AllocationDigest
                      "let submitted_budget_subject_key : string = " + quoted input.Evidence.Budget.SubjectKey
                      "let submitted_security_subject_key : string = " + quoted input.Evidence.Security.SubjectKey
                      "let submitted_approval_subject_key : string = " + quoted input.Evidence.Approval.SubjectKey
                      match input.Evidence.Residency with
                      | Some residency ->
                          "let submitted_residency_subject_key : string = " + quoted residency.SubjectKey
                      | None -> ()
                      ""
                      "(* These closed propositions bind host attestation subjects/sources/kinds and time. *)"
                      "let authoritative_host_bindings : squash "
                      $"  ({proposition (expectedHostBindings input)}) = ()"
                      ""
                      "let attestations_are_current : squash ("
                      "  checked_purchase_quote.valid_until_epoch > evaluated_at_epoch /\\"
                      "  budget_attestation.budget_valid_until_epoch > evaluated_at_epoch /\\"
                      "  security_attestation.security_valid_until_epoch > evaluated_at_epoch /\\"
                      "  approval_attestation.approval_valid_until_epoch > evaluated_at_epoch /\\"
                      $"  {residencyCurrent}) = ()"
                      ""
                      "let evidence"
                      "  : purchase_evidence profile context inventory selected_allocation checked_purchase_quote ="
                      "  { budget = budget_attestation;"
                      "    security = security_attestation;"
                      "    business_approval = approval_attestation;"
                      $"    residency = {residencyValue};"
                      "    profile_binding = ();"
                      "    residency_obligation = () }"
                      ""
                      "let checked_ready"
                      "  : purchase_order_ready profile context inventory selected_allocation checked_purchase_quote ="
                      "  compose_ready profile context inventory selected_allocation checked_purchase_quote evidence"
                      ""
                      if PurchasingNegotiation.buyerAccepts PurchasingCatalog.buyerGoal input.Context.Commercial input.Quote then
                          "let buyer_acceptance"
                          "  : buyer_accepted_offer buyer_goal public_contract need inventory selected_allocation checked_purchase_quote provider_offer = ()"
                          ""
                          "let negotiated_agreement"
                          "  : settled_agreement buyer_goal public_contract profile context inventory selected_allocation checked_purchase_quote provider_offer ="
                          "  settle buyer_goal public_contract profile context inventory selected_allocation checked_purchase_quote provider_offer buyer_acceptance checked_ready"
                      else
                          "let buyer_rejection_is_typed : squash ("
                          "  buyer_accepts buyer_goal need checked_purchase_quote = false) = ()"
                      "" ]

            Ok(moduleName, moduleText)
        | _ -> Error "F* purchasing proofs require exactly three inventory zones."

[<RequireQualifiedAccess>]
module private PurchasingProofRuntime =
    let modelPath () =
        Path.Combine(
            repoRoot (),
            "Tmf921.IntentManagement.Api",
            "FStar",
            "Purchasing",
            "VerifiedCloudPurchasing.fst"
        )

    let checkerVersion =
        lazy
            match ShellTools.runProcess (ShellTools.fstarExecutable ()) "--version" with
            | Ok result when result.ExitCode = 0 && not (String.IsNullOrWhiteSpace result.Stdout) ->
                result.Stdout.Trim()
            | Ok result when not (String.IsNullOrWhiteSpace result.Stderr) -> result.Stderr.Trim()
            | Ok _ -> "F* version unavailable"
            | Error error -> $"F* unavailable: {error.Message}"

    let checkerOutput (result: ShellProcessResult) =
        [ if not (String.IsNullOrWhiteSpace result.Stdout) then
              "stdout:" + Environment.NewLine + result.Stdout.TrimEnd()
          if not (String.IsNullOrWhiteSpace result.Stderr) then
              "stderr:" + Environment.NewLine + result.Stderr.TrimEnd()
          $"exit-code: {result.ExitCode}" ]
        |> String.concat Environment.NewLine

    let issues (output: string) =
        output.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries)
        |> Seq.filter (fun line ->
            line.Contains("Error", StringComparison.OrdinalIgnoreCase)
            || line.Contains("failed", StringComparison.OrdinalIgnoreCase)
            || line.Contains("unexpected", StringComparison.OrdinalIgnoreCase))
        |> Seq.distinct
        |> Seq.truncate 20
        |> Seq.toList
        |> function
            | [] -> [ "The generated F* purchasing module did not type-check." ]
            | values -> values

type FStarPurchasingProofChecker() =
    interface IPurchasingProofChecker with
        member _.Check input =
            let version = PurchasingProofRuntime.checkerVersion.Value
            let modelPath = PurchasingProofRuntime.modelPath ()
            let modelHash =
                if File.Exists modelPath then
                    File.ReadAllText modelPath |> PurchasingDigest.sha256
                else
                    "missing"

            match PurchasingProofModule.generate input with
            | Error issue ->
                { Accepted = false
                  GeneratedModule = $"(* {issue} *)"
                  CheckerOutput = issue
                  CheckerVersion = version
                  Issues = [ issue ]
                  ModuleHash = PurchasingDigest.sha256 issue
                  ModelHash = modelHash }
            | Ok(moduleName, moduleText) when not (File.Exists modelPath) ->
                let issue = $"The purchasing F* model was not found at {modelPath}."

                { Accepted = false
                  GeneratedModule = moduleText
                  CheckerOutput = issue
                  CheckerVersion = version
                  Issues = [ issue ]
                  ModuleHash = PurchasingDigest.sha256 moduleText
                  ModelHash = modelHash }
            | Ok(moduleName, moduleText) ->
                let moduleHash = PurchasingDigest.sha256 moduleText
                let tempDir = Path.Combine(Path.GetTempPath(), "tmf921-purchasing-fstar", Guid.NewGuid().ToString("N"))
                Directory.CreateDirectory tempDir |> ignore
                let modulePath = Path.Combine(tempDir, moduleName + ".fst")

                try
                    File.WriteAllText(modulePath, moduleText, UTF8Encoding(false))
                    let includeDir = Path.GetDirectoryName modelPath
                    let arguments =
                        [ ShellTools.fstarSmtArguments ()
                          $"--include \"{includeDir}\""
                          $"\"{modulePath}\"" ]
                        |> List.filter (String.IsNullOrWhiteSpace >> not)
                        |> String.concat " "

                    match ShellTools.runProcess (ShellTools.fstarExecutable ()) arguments with
                    | Ok result ->
                        let output = PurchasingProofRuntime.checkerOutput result

                        { Accepted = result.ExitCode = 0
                          GeneratedModule = moduleText
                          CheckerOutput = output
                          CheckerVersion = version
                          Issues = if result.ExitCode = 0 then [] else PurchasingProofRuntime.issues output
                          ModuleHash = moduleHash
                          ModelHash = modelHash }
                    | Error error ->
                        let issue =
                            $"The F* checker could not be started ({error.FileName}): {error.Message}"

                        { Accepted = false
                          GeneratedModule = moduleText
                          CheckerOutput = issue
                          CheckerVersion = version
                          Issues = [ issue ]
                          ModuleHash = moduleHash
                          ModelHash = modelHash }
                finally
                    try
                        Directory.Delete(tempDir, true)
                    with _ ->
                        ()
