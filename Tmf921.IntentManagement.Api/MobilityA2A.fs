namespace Tmf921.IntentManagement.Api

open System
open System.Collections.Generic
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open A2A

[<RequireQualifiedAccess>]
module MobilityA2A =
    let agentCard () =
        AgentCard(
            Name = MobilityCatalog.ProviderAgent,
            Description = "Proof-checks, signs, amends, and commits Metro City transit-connectivity agreements.",
            Version = "1.0.0",
            DocumentationUrl = "http://localhost:5000/mobility/",
            SupportedInterfaces =
                List<AgentInterface>(
                    [ AgentInterface(
                          Url = "http://localhost:5000/a2a/mobility-http",
                          ProtocolBinding = "HTTP+JSON",
                          ProtocolVersion = "1.0")
                      AgentInterface(
                          Url = "http://localhost:5000/a2a/mobility",
                          ProtocolBinding = "JSONRPC",
                          ProtocolVersion = "1.0") ]
                ),
            DefaultInputModes = List<string>([ "application/json"; "text/plain" ]),
            DefaultOutputModes = List<string>([ "application/json" ]),
            Capabilities =
                AgentCapabilities(
                    Streaming = Nullable false,
                    PushNotifications = Nullable false,
                    ExtendedAgentCard = Nullable false,
                    Extensions =
                        List<AgentExtension>(
                            [ AgentExtension(
                                  Uri = MobilityCatalog.ExtensionUri,
                                  Description = "Exact-revision proof, evidence, ES256 signature, amendment, and atomic-commit semantics.",
                                  Required = Nullable true) ]
                        )
                ),
            Skills =
                List<AgentSkill>(
                    [ AgentSkill(
                          Id = MobilityCatalog.SkillId,
                          Name = "Proof-checked transit connectivity",
                          Description = "Negotiates an assured connectivity reservation between a municipal fleet agent and a corridor provider.",
                          Tags = List<string>([ "TMF921"; "smart-mobility"; "proof-carrying"; "agreement" ]),
                          Examples = List<string>([ "Submit the Metro City stadium-event connectivity proposal." ]),
                          InputModes = List<string>([ "application/json"; "text/plain" ]),
                          OutputModes = List<string>([ "application/json" ])) ]
                ))

    let message taskId contextId text =
        Message(
            Role = Role.Agent,
            MessageId = Guid.NewGuid().ToString("N"),
            TaskId = taskId,
            ContextId = contextId,
            Parts = List<Part>([ Part.FromText(text) ]),
            Extensions = List<string>([ MobilityCatalog.ExtensionUri ]))

type MobilityA2AAgentHandler(store: IMobilityAgreementStore) =
    let serialize value = JsonSerializer.Serialize(value, serializerOptions)

    let parseRequest (text: string) =
        try
            let value = JsonSerializer.Deserialize<MobilityProposalRequest>(text, serializerOptions)
            if isNull (box value) then MobilityCatalog.initialRequest () else value
        with _ ->
            MobilityCatalog.initialRequest ()

    let errorText = function
        | MobilityNotFound id -> $"Task '{id}' was not found."
        | MobilityInvalid failures -> failures |> List.map _.message |> String.concat " "
        | MobilityWrongState state -> $"The workflow action is not valid from state '{state}'."
        | MobilitySignatureRejected value -> value
        | MobilityReplayDetected id -> $"Replay detected for signature '{id}'."
        | MobilityCapacityExhausted -> "Corridor vehicle capacity is exhausted."
        | MobilityAlreadyCommitted id -> $"Task '{id}' is already committed."

    interface IAgentHandler with
        member _.ExecuteAsync(context: RequestContext, queue: AgentEventQueue, cancellationToken: CancellationToken) =
            task {
                let updater = TaskUpdater(queue, context.TaskId, context.ContextId)
                let text = if String.IsNullOrWhiteSpace context.UserText then "" else context.UserText.Trim()
                let action = text.ToLowerInvariant()

                if not context.IsContinuation then
                    do! updater.SubmitAsync(cancellationToken).AsTask()
                    do! updater.StartWorkAsync(MobilityA2A.message context.TaskId context.ContextId "Checking the submitted TMF921 mobility intent.", cancellationToken).AsTask()
                    match store.CreateWithIds(context.TaskId, context.ContextId, parseRequest text) with
                    | Error error ->
                        do! updater.RejectAsync(MobilityA2A.message context.TaskId context.ContextId (errorText error), cancellationToken).AsTask()
                    | Ok view ->
                        let parts = List<Part>([ Part.FromText(serialize view) ])
                        do! updater.AddArtifactAsync(parts, "checked-offer", "Checked mobility offer", "Provider-signed offer and evidence graph.", true, false, cancellationToken).AsTask()
                        do! updater.RequireInputAsync(MobilityA2A.message context.TaskId context.ContextId "Offer issued. Reply 'verify' to check its proof and provider signature.", cancellationToken).AsTask()
                else
                    let operation =
                        if action.Contains("commit", StringComparison.Ordinal) then store.Commit context.TaskId
                        elif action.Contains("accept", StringComparison.Ordinal) then store.Accept context.TaskId
                        elif action.Contains("verify", StringComparison.Ordinal) then store.Verify context.TaskId
                        else Error(MobilityWrongState "Expected one of: verify, accept, commit")

                    match operation with
                    | Error error ->
                        do! updater.FailAsync(MobilityA2A.message context.TaskId context.ContextId (errorText error), cancellationToken).AsTask()
                    | Ok view when view.state = "Committed" ->
                        let parts = List<Part>([ Part.FromText(serialize view) ])
                        do! updater.AddArtifactAsync(parts, "service-reservation", "Service reservation", "Atomic Metro City connectivity reservation.", true, false, cancellationToken).AsTask()
                        do! updater.CompleteAsync(MobilityA2A.message context.TaskId context.ContextId "Mutual agreement committed; service reservation issued.", cancellationToken).AsTask()
                    | Ok view ->
                        let next = if view.state = "OfferVerified" then "accept" else "commit"
                        do! updater.RequireInputAsync(MobilityA2A.message context.TaskId context.ContextId $"{view.state}. Reply '{next}' to continue.", cancellationToken).AsTask()
            }

        member _.CancelAsync(context: RequestContext, queue: AgentEventQueue, cancellationToken: CancellationToken) =
            task {
                let updater = TaskUpdater(queue, context.TaskId, context.ContextId)
                match store.Cancel context.TaskId with
                | Ok _ -> do! updater.CancelAsync(cancellationToken).AsTask()
                | Error error -> do! updater.FailAsync(MobilityA2A.message context.TaskId context.ContextId (errorText error), cancellationToken).AsTask()
            }
