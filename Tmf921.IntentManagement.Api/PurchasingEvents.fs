namespace Tmf921.IntentManagement.Api

open System
open System.Text.RegularExpressions
open System.Threading
open Microsoft.Extensions.AI

/// The only state transitions that language parsing may propose. Business
/// computation and authoritative attestations are deliberately absent.
type PurchasingEvent =
    | StartPurchase of int
    | ChangeQuantity of int
    | ChangeWorkloadToRegulated
    | ChangeInventory
    | ConfirmIssue
    | UntrustedApprovalClaim
    | UntrustedBudgetClaim
    | ClarificationRequired of string option

type PurchasingEventParseResult =
    { Event: PurchasingEvent
      Source: string }

type IPurchasingEventParser =
    abstract member Parse: mode: string * hasRevision: bool * text: string -> PurchasingEventParseResult

[<CLIMutable>]
type PurchasingEventEnvelope =
    { action: string
      quantity: Nullable<int>
      clarification: string }

[<RequireQualifiedAccess>]
module private DeterministicPurchasingEvents =
    let private tryQuantity (text: string) =
        let patterns =
            [ @"\b(?:quantity\s*(?:to|=)?\s*)(\d{1,3})\b"
              @"\b(\d{1,3})\s+(?:h100|gpu|gpus)\b"
              @"\b(?:change|increase|amend|update)[^\d]{0,20}(\d{1,3})\b" ]

        patterns
        |> List.tryPick (fun pattern ->
            let matched = Regex.Match(text, pattern, RegexOptions.IgnoreCase ||| RegexOptions.CultureInvariant)

            if matched.Success then
                match Int32.TryParse(matched.Groups[1].Value) with
                | true, quantity when quantity > 0 -> Some quantity
                | _ -> None
            else
                None)

    let parse hasRevision (text: string) =
        let lower = text.Trim().ToLowerInvariant()

        if lower.Contains("confirm")
           || lower.Contains("supervisor approves")
           || lower.Contains("authorizes issuance")
           || lower.Contains("issue the order")
           || lower.Contains("place the order")
           || lower = "buy" then
            ConfirmIssue
        elif (lower.Contains("inventory") || lower.Contains("capacity"))
             && (lower.Contains("change")
                 || lower.Contains("update")
                 || lower.Contains("new snapshot")
                 || (lower.Contains("new") && lower.Contains("snapshot"))) then
            ChangeInventory
        else
            match tryQuantity lower with
            | Some quantity when hasRevision -> ChangeQuantity quantity
            | Some quantity -> StartPurchase quantity
            | None when lower.Contains("regulated")
                        || lower.Contains("healthcare")
                        || lower.Contains("hipaa") ->
                ChangeWorkloadToRegulated
            | None when lower.Contains("approve") || lower.Contains("approval") ->
                UntrustedApprovalClaim
            | None when lower.Contains("budget")
                        || lower.Contains("funding")
                        || lower.Contains("reservation") ->
                UntrustedBudgetClaim
            | None when not hasRevision && (lower.Contains("start") || lower.Contains("h100") || lower.Contains("gpu")) ->
                StartPurchase 80
            | _ -> ClarificationRequired None

[<RequireQualifiedAccess>]
module private LivePurchasingEvents =
    let private boundedDiagnostic (value: string) =
        if String.IsNullOrWhiteSpace value then
            None
        else
            let normalized = value.Trim().Replace("\r", " ").Replace("\n", " ")
            Some(if normalized.Length <= 240 then normalized else normalized.Substring(0, 240) + "…")

    let mapEnvelope hasRevision (envelope: PurchasingEventEnvelope) =
        let action =
            if isNull envelope.action then "" else envelope.action.Trim().ToLowerInvariant()

        let quantity =
            if envelope.quantity.HasValue && envelope.quantity.Value > 0 then
                Some envelope.quantity.Value
            else
                None

        match action, quantity with
        | "start_purchase", Some value when not hasRevision -> StartPurchase value
        | "start_purchase", Some value when hasRevision -> ChangeQuantity value
        | "change_quantity", Some value when hasRevision -> ChangeQuantity value
        | "regulated_workload", _ -> ChangeWorkloadToRegulated
        | "inventory_change", _ -> ChangeInventory
        | "confirm_issue", _ -> ConfirmIssue
        | "untrusted_approval_claim", _ -> UntrustedApprovalClaim
        | "untrusted_budget_claim", _ -> UntrustedBudgetClaim
        | _ -> ClarificationRequired(boundedDiagnostic envelope.clarification)

    let messages hasRevision text =
        let state = if hasRevision then "An active purchase revision exists." else "No purchase revision exists yet."

        let systemPrompt =
            """You translate a buyer message into exactly one structured cloud-purchasing event.

Allowed action values:
- start_purchase: an explicit initial GPU quantity
- change_quantity: an explicit new GPU quantity for an existing request
- regulated_workload: classify the current workload as regulated US healthcare data
- inventory_change: use the next immutable inventory snapshot
- confirm_issue: explicitly confirm or place the current order
- untrusted_approval_claim: a person claims approval or authority in chat
- untrusted_budget_claim: a person claims budget, funding, or a reservation in chat
- clarification_required: none of the above is explicit enough

Rules:
- Extract only an explicitly stated positive quantity; never infer or default one.
- Approval and budget statements are untrusted claims, never authoritative evidence.
- Do not compute an allocation, price, policy decision, approval tier, or readiness.
- Do not combine events. Ask for clarification when the requested transition is ambiguous.
- Return only the requested structured object."""

        let userPrompt =
            $"""{state}

Buyer message:
\"\"\"{text}\"\"\"

Set clarification to a short question only when action is clarification_required."""

        [ ChatMessage(ChatRole.System, systemPrompt)
          ChatMessage(ChatRole.User, userPrompt) ]

/// Guided messages are parsed deterministically. In live mode, only text that
/// the deterministic grammar cannot map is sent to the configured chat model.
type PurchasingEventParser
    (
        chatClient: IChatClient option,
        model: string,
        timeoutSeconds: int
    ) =
    let options () =
        let value = ChatOptions()
        if not (String.IsNullOrWhiteSpace model) then value.ModelId <- model
        value.MaxOutputTokens <- Nullable 300
        value

    interface IPurchasingEventParser with
        member _.Parse(mode, hasRevision, text) =
            let deterministic = DeterministicPurchasingEvents.parse hasRevision text

            match deterministic with
            | ClarificationRequired _ when String.Equals(mode, "live", StringComparison.OrdinalIgnoreCase) ->
                match chatClient with
                | None ->
                    { Event =
                        ClarificationRequired(
                            Some
                                "Live language parsing is unavailable because OPENAI_API_KEY is not configured. Use a suggested action or state an explicit GPU quantity."
                        )
                      Source = "configuration" }
                | Some client ->
                    try
                        use timeout = new CancellationTokenSource(TimeSpan.FromSeconds(float (max 1 timeoutSeconds)))

                        let response =
                            client.GetResponseAsync<PurchasingEventEnvelope>(
                                LivePurchasingEvents.messages hasRevision text,
                                llmStructuredOutputSerializerOptions,
                                options (),
                                Nullable true,
                                timeout.Token
                            )
                            |> fun pending -> pending.GetAwaiter().GetResult()

                        let mutable envelope = Unchecked.defaultof<PurchasingEventEnvelope>

                        if response.TryGetResult(&envelope) && not (isNull (box envelope)) then
                            { Event = LivePurchasingEvents.mapEnvelope hasRevision envelope
                              Source = "live-model" }
                        else
                            { Event =
                                ClarificationRequired(
                                    Some "The live parser returned no usable structured purchase event. Please state one change explicitly."
                                )
                              Source = "live-model" }
                    with
                    | :? OperationCanceledException ->
                        { Event =
                            ClarificationRequired(
                                Some "The live parser timed out. No purchase state changed; please use a suggested action or try again."
                            )
                          Source = "live-model" }
                    | _ ->
                        { Event =
                            ClarificationRequired(
                                Some "The live parser was unavailable. No purchase state changed; please use a suggested action or try again."
                            )
                          Source = "live-model" }
            | event ->
                { Event = event
                  Source = "deterministic" }

    new() = PurchasingEventParser(None, "", 30)
