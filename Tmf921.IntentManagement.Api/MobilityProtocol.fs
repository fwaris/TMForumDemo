namespace Tmf921.IntentManagement.Api

open System
open System.Collections.Concurrent
open System.Collections.Generic

type IMobilityClock =
    abstract member UtcNow: DateTimeOffset

type SystemMobilityClock() =
    interface IMobilityClock with
        member _.UtcNow = DateTimeOffset.UtcNow

[<CLIMutable>]
type MobilityEvidenceView =
    { id: string
      kind: string
      source: string
      subjectDigest: string
      expiresAt: DateTimeOffset
      amountCents: Nullable<int64>
      reusedFromRevision: Nullable<int> }

[<CLIMutable>]
type MobilitySignatureView =
    { id: string
      algorithm: string
      keyId: string
      role: string
      payloadDigest: string
      nonce: string
      issuedAt: DateTimeOffset
      expiresAt: DateTimeOffset }

[<CLIMutable>]
type MobilityOfferView =
    { termsDigest: string
      offerDigest: string
      corridor: string
      serviceStart: DateTimeOffset
      serviceEnd: DateTimeOffset
      vehicleCount: int
      roadsideDeviceCount: int
      maxLatencyMs: int
      reportingIntervalMinutes: int
      preserveEmergencyTraffic: bool
      transitPriorityCoordination: bool
      quoteId: string
      fixedCents: int64
      vehicleHourCents: int64
      endpointHourCents: int64
      totalCents: int64
      expiresAt: DateTimeOffset
      providerSignature: MobilitySignatureView }

[<CLIMutable>]
type MobilityProofView =
    { accepted: bool
      checkerVersion: string
      moduleHash: string
      modelHash: string
      issues: string array
      generatedFStar: string }

[<CLIMutable>]
type MobilityTimelineEntry =
    { sequence: int
      state: string
      a2aState: string
      actor: string
      summary: string
      at: DateTimeOffset }

[<CLIMutable>]
type MobilityReservationView =
    { id: string
      vehicleCount: int
      roadsideDeviceCount: int
      totalCents: int64
      contractDigest: string
      committedAt: DateTimeOffset }

[<CLIMutable>]
type MobilityAgreementView =
    { taskId: string
      contextId: string
      revision: int
      state: string
      a2aState: string
      supersedesTaskId: string
      supersededByTaskId: string
      consumerAgent: string
      providerAgent: string
      extensionUri: string
      offer: MobilityOfferView
      evidence: MobilityEvidenceView array
      proof: MobilityProofView
      acceptanceSignature: MobilitySignatureView
      reservation: MobilityReservationView
      timeline: MobilityTimelineEntry array }

[<CLIMutable>]
type MobilityDemoView =
    { scenario: string
      capacityRemaining: int
      committedBudgetCents: int64
      agreements: MobilityAgreementView array }

type MobilityProtocolError =
    | MobilityNotFound of string
    | MobilityInvalid of MobilityFailure list
    | MobilityWrongState of string
    | MobilitySignatureRejected of string
    | MobilityReplayDetected of string
    | MobilityCapacityExhausted
    | MobilityAlreadyCommitted of string

type private MobilitySession =
    { Sync: obj
      TaskId: string
      ContextId: string
      Revision: int
      SupersedesTaskId: string option
      mutable SupersededByTaskId: string option
      mutable State: string
      mutable A2AState: string
      Offer: MobilityOffer
      mutable Proof: MobilityProofCheckResult option
      mutable Checked: CheckedMobilityOffer option
      mutable Acceptance: MobilityConsumerAcceptance option
      mutable Reservation: MobilityReservation option
      mutable Timeline: MobilityTimelineEntry list
      ReusedFromRevision: Map<string, int> }

type IMobilityAgreementStore =
    abstract member Create: MobilityProposalRequest -> Result<MobilityAgreementView, MobilityProtocolError>
    abstract member CreateWithIds: string * string * MobilityProposalRequest -> Result<MobilityAgreementView, MobilityProtocolError>
    abstract member TryGet: string -> MobilityAgreementView option
    abstract member List: unit -> MobilityAgreementView array
    abstract member Verify: string -> Result<MobilityAgreementView, MobilityProtocolError>
    abstract member Accept: string -> Result<MobilityAgreementView, MobilityProtocolError>
    abstract member Commit: string -> Result<MobilityAgreementView, MobilityProtocolError>
    abstract member Amend: string * MobilityAmendmentRequest -> Result<MobilityAgreementView, MobilityProtocolError>
    abstract member Cancel: string -> Result<MobilityAgreementView, MobilityProtocolError>
    abstract member ResetDemo: unit -> Result<MobilityDemoView, MobilityProtocolError>
    abstract member Demo: unit -> MobilityDemoView

type MobilityAgreementStore(clock: IMobilityClock, proofChecker: IMobilityProofChecker) =
    let sessions = ConcurrentDictionary<string, MobilitySession>()
    let providerSigner = MobilitySigner("civiclink-provider-p256-v1")
    let consumerSigner = MobilitySigner("metro-fleet-consumer-p256-v1")
    let commitSync = obj()
    let consumedSignatures = HashSet<string>(StringComparer.Ordinal)
    let mutable capacityRemaining = 80
    let mutable committedBudgetCents = 0L

    let stateA2A state =
        match state with
        | "ProposalSubmitted" -> "submitted"
        | "ProviderChecking" -> "working"
        | "OfferIssued"
        | "OfferVerified"
        | "AcceptanceSigned" -> "input-required"
        | "Committed" -> "completed"
        | "Rejected" -> "rejected"
        | "Cancelled"
        | "Superseded" -> "canceled"
        | _ -> "failed"

    let event actor summary state (session: MobilitySession) =
        let entry =
            { sequence = session.Timeline.Length + 1
              state = state
              a2aState = stateA2A state
              actor = actor
              summary = summary
              at = clock.UtcNow }

        session.State <- state
        session.A2AState <- entry.a2aState
        session.Timeline <- session.Timeline @ [ entry ]

    let evidenceName = function
        | MobilityEvidenceKind.Capacity -> "capacity"
        | MobilityEvidenceKind.Safety -> "safety"
        | MobilityEvidenceKind.Quote -> "quote"
        | MobilityEvidenceKind.Budget -> "budget"
        | MobilityEvidenceKind.CityMandate -> "cityMandate"

    let signatureView (signature: MobilityEnvelopeSignature) =
        { id = signature.Id
          algorithm = signature.Algorithm
          keyId = signature.KeyId
          role = signature.Role
          payloadDigest = signature.PayloadDigest
          nonce = signature.Nonce
          issuedAt = signature.IssuedAt
          expiresAt = signature.ExpiresAt }

    let evidenceView reused (evidence: MobilityEvidence) =
        let name = evidenceName evidence.Kind
        { id = evidence.Id
          kind = name
          source = evidence.Source
          subjectDigest = evidence.SubjectDigest
          expiresAt = evidence.ExpiresAt
          amountCents = evidence.AmountCents |> Option.map Nullable |> Option.defaultValue (Nullable())
          reusedFromRevision = reused |> Map.tryFind name |> Option.map Nullable |> Option.defaultValue (Nullable()) }

    let view (session: MobilitySession) =
        let offer = session.Offer
        let terms = offer.Terms
        let evidence =
            [ offer.Evidence.Capacity
              offer.Evidence.Safety
              offer.Evidence.Quote
              offer.Evidence.Budget
              yield! offer.Evidence.CityMandate |> Option.toList ]
            |> List.map (evidenceView session.ReusedFromRevision)
            |> List.toArray

        let proof =
            session.Proof
            |> Option.map (fun value ->
                { accepted = value.Accepted
                  checkerVersion = value.CheckerVersion
                  moduleHash = value.ModuleHash
                  modelHash = value.ModelHash
                  issues = value.Issues |> List.toArray
                  generatedFStar = value.GeneratedModule })
            |> Option.toObj

        let acceptance = session.Acceptance |> Option.map (fun value -> signatureView value.Signature) |> Option.toObj
        let reservation =
            session.Reservation
            |> Option.map (fun value ->
                { id = value.Id
                  vehicleCount = value.VehicleCount
                  roadsideDeviceCount = value.RoadsideDeviceCount
                  totalCents = value.TotalCents
                  contractDigest = value.ContractDigest
                  committedAt = value.CommittedAt })
            |> Option.toObj

        { taskId = session.TaskId
          contextId = session.ContextId
          revision = session.Revision
          state = session.State
          a2aState = session.A2AState
          supersedesTaskId = session.SupersedesTaskId |> Option.toObj
          supersededByTaskId = session.SupersededByTaskId |> Option.toObj
          consumerAgent = MobilityCatalog.ConsumerAgent
          providerAgent = MobilityCatalog.ProviderAgent
          extensionUri = MobilityCatalog.ExtensionUri
          offer =
            { termsDigest = offer.TermsDigest
              offerDigest = MobilityDigest.offer offer
              corridor = terms.Corridor
              serviceStart = terms.ServiceStart
              serviceEnd = terms.ServiceEnd
              vehicleCount = terms.VehicleCount
              roadsideDeviceCount = terms.RoadsideDeviceCount
              maxLatencyMs = terms.MaxLatencyMs
              reportingIntervalMinutes = terms.ReportingIntervalMinutes
              preserveEmergencyTraffic = terms.PreserveEmergencyTraffic
              transitPriorityCoordination = terms.TransitPriorityCoordination
              quoteId = offer.Quote.Id
              fixedCents = offer.Quote.FixedCents
              vehicleHourCents = offer.Quote.VehicleHourCents
              endpointHourCents = offer.Quote.EndpointHourCents
              totalCents = offer.Quote.TotalCents
              expiresAt = offer.ExpiresAt
              providerSignature = signatureView offer.ProviderSignature }
          evidence = evidence
          proof = proof
          acceptanceSignature = acceptance
          reservation = reservation
          timeline = session.Timeline |> List.toArray }

    let termsFrom (request: MobilityProposalRequest) : MobilityTerms =
        { Corridor = request.corridor
          ServiceStart = request.serviceStart
          ServiceEnd = request.serviceEnd
          VehicleCount = request.vehicleCount
          RoadsideDeviceCount = request.roadsideDeviceCount
          MaxLatencyMs = request.maxLatencyMs
          ReportingIntervalMinutes = request.reportingIntervalMinutes
          PreserveEmergencyTraffic = request.preserveEmergencyTraffic
          TransitPriorityCoordination = request.transitPriorityCoordination }

    let issue (kind: MobilityEvidenceKind) source subject (amount: int64 option) (expires: DateTimeOffset) : MobilityEvidence =
        let name = evidenceName kind
        { Id = name + "-" + MobilityDigest.short (MobilityDigest.sha256 $"{subject}|{amount}|{source}")
          Kind = kind
          SubjectDigest = subject
          Source = source
          ExpiresAt = expires
          AmountCents = amount }

    let tryReuse (now: DateTimeOffset) (kind: MobilityEvidenceKind) subject (previous: MobilitySession option) =
        previous
        |> Option.bind (fun session ->
            let values =
                [ session.Offer.Evidence.Capacity
                  session.Offer.Evidence.Safety
                  session.Offer.Evidence.Quote
                  session.Offer.Evidence.Budget
                  yield! session.Offer.Evidence.CityMandate |> Option.toList ]
            values |> List.tryFind (fun value -> value.Kind = kind && value.SubjectDigest = subject && value.ExpiresAt > now))

    let createSession taskId contextId revision supersedes (request: MobilityProposalRequest) (previous: MobilitySession option) =
        let now = clock.UtcNow
        let terms = termsFrom request
        let failures = MobilityRules.validateTerms terms
        if not failures.IsEmpty then Error(MobilityInvalid failures)
        elif terms.TransitPriorityCoordination && String.IsNullOrWhiteSpace request.cityMandateId then
            Error(MobilityInvalid [ { code = "MISSING_CITY_MANDATE"; message = "A city mandate identifier is required."; evidenceKind = Some "cityMandate" } ])
        else
            let calculatedQuote = MobilityPricing.calculate now terms
            let quote =
                previous
                |> Option.map _.Offer.Quote
                |> Option.filter (fun old ->
                    old.TermsDigest = calculatedQuote.TermsDigest
                    && old.TotalCents = calculatedQuote.TotalCents
                    && old.ExpiresAt > now)
                |> Option.defaultValue calculatedQuote
            let capacitySubject = MobilityDigest.capacitySubject terms
            let safetySubject = MobilityDigest.safetySubject terms
            let quoteSubject = MobilityDigest.quote quote
            let budgetSubject = MobilityDigest.budgetSubject quoteSubject
            let mandateSubject = MobilityDigest.mandateSubject terms

            let reuseOrIssue kind source subject amount duration =
                tryReuse now kind subject previous
                |> Option.defaultWith (fun () -> issue kind source subject amount (now.Add duration))

            let capacity = reuseOrIssue MobilityEvidenceKind.Capacity "CivicLink Inventory Authority" capacitySubject None (TimeSpan.FromHours 2.0)
            let safety = reuseOrIssue MobilityEvidenceKind.Safety "Metro City Emergency Operations" safetySubject None (TimeSpan.FromHours 4.0)
            let quoteEvidence = reuseOrIssue MobilityEvidenceKind.Quote "CivicLink Pricing Authority" quoteSubject None (TimeSpan.FromMinutes 30.0)
            let budget =
                tryReuse now MobilityEvidenceKind.Budget budgetSubject previous
                |> Option.filter (fun value -> value.AmountCents |> Option.defaultValue 0L >= request.budgetReservationCents)
                |> Option.defaultWith (fun () -> issue MobilityEvidenceKind.Budget "Metro Fleet Budget Service" budgetSubject (Some request.budgetReservationCents) (now.AddMinutes 45.0))
            let mandate =
                if terms.TransitPriorityCoordination then
                    Some(reuseOrIssue MobilityEvidenceKind.CityMandate "Metro City Transportation Department" mandateSubject None (TimeSpan.FromHours 6.0))
                else None

            let evidence = { Capacity = capacity; Safety = safety; Quote = quoteEvidence; Budget = budget; CityMandate = mandate }
            let expires = [ quote.ExpiresAt; capacity.ExpiresAt; safety.ExpiresAt; budget.ExpiresAt ] |> List.min
            let placeholder =
                { Id = "pending"; Algorithm = "ES256"; KeyId = "civiclink-provider-p256-v1"; Role = "provider"
                  PayloadDigest = "pending"; Nonce = "pending"; IssuedAt = now; ExpiresAt = expires; Value = "pending" }
            let unsigned =
                { TaskId = taskId; ContextId = contextId; Revision = revision; Terms = terms; TermsDigest = MobilityDigest.terms terms
                  Quote = quote; Evidence = evidence; ProviderSignature = placeholder; IssuedAt = now; ExpiresAt = expires }
            let offerDigest = MobilityDigest.offer unsigned
            let signature = providerSigner.Sign(taskId, contextId, revision, "provider", offerDigest, now, expires)
            let offer = { unsigned with ProviderSignature = signature }
            let reused =
                [ for item in [ capacity; safety; quoteEvidence; budget ] do
                      match previous with
                      | Some prior when
                          [ prior.Offer.Evidence.Capacity; prior.Offer.Evidence.Safety; prior.Offer.Evidence.Quote; prior.Offer.Evidence.Budget ]
                          |> List.exists (fun old -> old.Id = item.Id) -> evidenceName item.Kind, prior.Revision
                      | _ -> ()
                  match mandate, previous with
                  | Some item, Some prior when prior.Offer.Evidence.CityMandate |> Option.exists (fun old -> old.Id = item.Id) ->
                      evidenceName item.Kind, prior.Revision
                  | _ -> () ]
                |> Map.ofList
            let session =
                { Sync = obj(); TaskId = taskId; ContextId = contextId; Revision = revision; SupersedesTaskId = supersedes
                  SupersededByTaskId = None; State = "OfferIssued"; A2AState = "input-required"; Offer = offer; Proof = None
                  Checked = None; Acceptance = None; Reservation = None; Timeline = []; ReusedFromRevision = reused }
            event MobilityCatalog.ConsumerAgent "Submitted a TMF921 transit-connectivity intent." "ProposalSubmitted" session
            event MobilityCatalog.ProviderAgent "Checked corridor capacity, safety policy, price, and authority evidence." "ProviderChecking" session
            event MobilityCatalog.ProviderAgent "Issued an ES256-signed offer bound to this exact revision." "OfferIssued" session
            sessions[taskId] <- session
            Ok(view session)

    let find id =
        match sessions.TryGetValue id with
        | true, session -> Ok session
        | _ -> Error(MobilityNotFound id)

    let demoView () =
        { scenario = "Metro City stadium-event mobility connectivity"
          capacityRemaining = capacityRemaining
          committedBudgetCents = committedBudgetCents
          agreements =
            sessions.Values
            |> Seq.sortBy (fun value -> value.Revision)
            |> Seq.map view
            |> Seq.toArray }

    interface IMobilityAgreementStore with
        member _.Create request =
            let contextId = "metro-context-" + Guid.NewGuid().ToString("N").Substring(0, 12)
            let taskId = "mobility-task-" + Guid.NewGuid().ToString("N").Substring(0, 12)
            createSession taskId contextId 1 None request None

        member _.CreateWithIds(taskId, contextId, request) = createSession taskId contextId 1 None request None

        member _.TryGet id =
            match sessions.TryGetValue id with | true, value -> Some(view value) | _ -> None

        member _.List() = sessions.Values |> Seq.sortBy (fun value -> value.Offer.IssuedAt) |> Seq.map view |> Seq.toArray

        member _.Verify id =
            find id
            |> Result.bind (fun session ->
                lock session.Sync (fun () ->
                    if session.State <> "OfferIssued" then Error(MobilityWrongState session.State)
                    else
                        let now = clock.UtcNow
                        let digest = MobilityDigest.offer session.Offer
                        if not (providerSigner.Verify(session.TaskId, session.ContextId, session.Revision, "provider", digest, now, session.Offer.ProviderSignature)) then
                            Error(MobilitySignatureRejected "Provider offer signature is invalid, stale, or cross-transaction.")
                        else
                            let failures = MobilityRules.validateEvidence now session.Offer
                            if not failures.IsEmpty then Error(MobilityInvalid failures)
                            else
                                let proof = proofChecker.Check(now, session.Offer)
                                session.Proof <- Some proof
                                match MobilityCheckedOffer.tryCreate session.Offer proof with
                                | Error issues -> Error(MobilityInvalid(issues |> List.map (fun value -> { code = "FSTAR_REJECTED"; message = value; evidenceKind = Some "proof" })))
                                | Ok checkedOffer ->
                                    session.Checked <- Some checkedOffer
                                    event MobilityCatalog.ConsumerAgent "Verified the provider signature and discharged the F* agreement obligations." "OfferVerified" session
                                    Ok(view session)))

        member _.Accept id =
            find id
            |> Result.bind (fun session ->
                lock session.Sync (fun () ->
                    if session.State <> "OfferVerified" then Error(MobilityWrongState session.State)
                    else
                        let now = clock.UtcNow
                        let digest = MobilityDigest.offer session.Offer
                        let signature = consumerSigner.Sign(session.TaskId, session.ContextId, session.Revision, "consumer", digest, now, session.Offer.ExpiresAt)
                        session.Acceptance <- Some { TaskId = session.TaskId; ContextId = session.ContextId; Revision = session.Revision; OfferDigest = digest; Signature = signature; AcceptedAt = now }
                        event MobilityCatalog.ConsumerAgent "Signed acceptance of the exact checked offer digest." "AcceptanceSigned" session
                        Ok(view session)))

        member _.Commit id =
            find id
            |> Result.bind (fun session ->
                lock commitSync (fun () ->
                    lock session.Sync (fun () ->
                        if session.State = "Committed" then Error(MobilityAlreadyCommitted id)
                        elif session.State <> "AcceptanceSigned" then Error(MobilityWrongState session.State)
                        else
                            match session.Checked, session.Acceptance with
                            | Some checkedOffer, Some acceptance ->
                                let now = clock.UtcNow
                                let digest = MobilityDigest.offer session.Offer
                                if consumedSignatures.Contains acceptance.Signature.Id then Error(MobilityReplayDetected acceptance.Signature.Id)
                                elif not (consumerSigner.Verify(session.TaskId, session.ContextId, session.Revision, "consumer", digest, now, acceptance.Signature)) then
                                    Error(MobilitySignatureRejected "Consumer acceptance is invalid, stale, or cross-transaction.")
                                elif session.Offer.ExpiresAt <= now then
                                    Error(MobilityInvalid [ { code = "OFFER_EXPIRED"; message = "The checked offer expired before commit."; evidenceKind = None } ])
                                elif capacityRemaining < session.Offer.Terms.VehicleCount then Error MobilityCapacityExhausted
                                else
                                    let payload = MobilityCheckedOffer.payload checkedOffer
                                    if not payload.Proof.Accepted || payload.Offer.TaskId <> session.TaskId then
                                        Error(MobilityWrongState "Checked capability does not belong to this task.")
                                    else
                                        capacityRemaining <- capacityRemaining - session.Offer.Terms.VehicleCount
                                        committedBudgetCents <- committedBudgetCents + session.Offer.Quote.TotalCents
                                        consumedSignatures.Add acceptance.Signature.Id |> ignore
                                        let reservation =
                                            { Id = "reservation-" + MobilityDigest.short digest; TaskId = session.TaskId; ContextId = session.ContextId
                                              Revision = session.Revision; Corridor = session.Offer.Terms.Corridor
                                              VehicleCount = session.Offer.Terms.VehicleCount; RoadsideDeviceCount = session.Offer.Terms.RoadsideDeviceCount
                                              TotalCents = session.Offer.Quote.TotalCents; ContractDigest = digest; CommittedAt = now }
                                        session.Reservation <- Some reservation
                                        event MobilityCatalog.ProviderAgent "Atomically consumed capacity and budget and issued the service reservation." "Committed" session
                                        Ok(view session)
                            | _ -> Error(MobilityWrongState "Mutual agreement has not been constructed."))))

        member _.Amend(id, amendment) =
            find id
            |> Result.bind (fun previous ->
                lock previous.Sync (fun () ->
                    if previous.State = "Committed" then Error(MobilityWrongState previous.State)
                    elif previous.State = "Cancelled" || previous.State = "Superseded" then Error(MobilityWrongState previous.State)
                    else
                        let terms = previous.Offer.Terms
                        let request =
                            { corridor = terms.Corridor; serviceStart = terms.ServiceStart; serviceEnd = terms.ServiceEnd
                              vehicleCount = if amendment.vehicleCount.HasValue then amendment.vehicleCount.Value else terms.VehicleCount
                              roadsideDeviceCount = terms.RoadsideDeviceCount; maxLatencyMs = terms.MaxLatencyMs
                              reportingIntervalMinutes = terms.ReportingIntervalMinutes; preserveEmergencyTraffic = terms.PreserveEmergencyTraffic
                              transitPriorityCoordination = if amendment.transitPriorityCoordination.HasValue then amendment.transitPriorityCoordination.Value else terms.TransitPriorityCoordination
                              budgetReservationCents = if amendment.budgetReservationCents.HasValue then amendment.budgetReservationCents.Value else previous.Offer.Evidence.Budget.AmountCents |> Option.defaultValue previous.Offer.Quote.TotalCents
                              cityMandateId = if String.IsNullOrWhiteSpace amendment.cityMandateId then null else amendment.cityMandateId }
                        let taskId = "mobility-task-" + Guid.NewGuid().ToString("N").Substring(0, 12)
                        match createSession taskId previous.ContextId (previous.Revision + 1) (Some previous.TaskId) request (Some previous) with
                        | Error error -> Error error
                        | Ok created ->
                            previous.SupersededByTaskId <- Some taskId
                            event MobilityCatalog.ConsumerAgent $"Superseded by amendment revision {previous.Revision + 1}." "Superseded" previous
                            Ok created))

        member _.Cancel id =
            find id
            |> Result.bind (fun session ->
                lock session.Sync (fun () ->
                    if session.State = "Committed" then Error(MobilityWrongState session.State)
                    else
                        event MobilityCatalog.ConsumerAgent "Cancelled the outstanding A2A task." "Cancelled" session
                        Ok(view session)))

        member _.ResetDemo() =
            sessions.Clear()
            lock commitSync (fun () ->
                consumedSignatures.Clear()
                capacityRemaining <- 80
                committedBudgetCents <- 0L)
            match createSession "mobility-task-r1" "metro-context-stadium" 1 None (MobilityCatalog.initialRequest ()) None with
            | Ok _ -> Ok(demoView ())
            | Error error -> Error error

        member _.Demo() = demoView ()
