const API_ROOT = "/api/purchasing/v1/sessions";

const elements = {
  apiDot: document.getElementById("api-dot"),
  apiState: document.getElementById("api-state"),
  revisionChip: document.getElementById("revision-chip"),
  restartButton: document.getElementById("restart-button"),
  modeToggle: document.getElementById("mode-toggle"),
  transcript: document.getElementById("transcript"),
  suggestions: document.getElementById("suggestions"),
  form: document.getElementById("message-form"),
  input: document.getElementById("message-input"),
  sendButton: document.getElementById("send-button"),
  readiness: document.getElementById("readiness-badge"),
  contractSummary: document.getElementById("contract-summary"),
  goalSummary: document.getElementById("goal-summary"),
  commitmentSummary: document.getElementById("commitment-summary"),
  requestRibbon: document.getElementById("request-ribbon"),
  allocationStatus: document.getElementById("allocation-status"),
  zoneBars: document.getElementById("zone-bars"),
  constraintRow: document.getElementById("constraint-row"),
  totalCost: document.getElementById("total-cost"),
  costLines: document.getElementById("cost-lines"),
  evidenceFlow: document.getElementById("evidence-flow"),
  comparisonGrid: document.getElementById("comparison-grid"),
  auditOutput: document.getElementById("audit-output")
};

let activeSession = null;
let auditKind = "fstar";
let busy = false;
let sessionMode = "guided";

function first(...values) {
  return values.find((value) => value !== undefined && value !== null);
}

function asArray(value) {
  if (!value) return [];
  return Array.isArray(value) ? value : Object.values(value);
}

function normalizeStatus(value) {
  const normalized = String(value ?? "waiting").toLowerCase();
  if (normalized.includes("rejected")) return "rejected";
  if (["pass", "passed", "accepted", "allow", "allowed", "valid", "ready", "proof-ready", "proof-checked", "satisfied", "success", "issued", "settled", "true"].includes(normalized)) return "accepted";
  if (["fail", "failed", "rejected", "deny", "denied", "invalid", "stale", "false"].includes(normalized)) return "rejected";
  if (["skipped", "missing", "pending", "waiting", "none", "unknown"].includes(normalized)) return "skipped";
  return normalized;
}

function money(value, formatted) {
  if (formatted) return formatted;
  if (value === undefined || value === null) return "—";
  const numeric = Number(value);
  if (!Number.isFinite(numeric)) return String(value);
  const dollars = numeric > 10_000_000 ? numeric / 100 : numeric;
  return new Intl.NumberFormat("en-US", {
    style: "currency",
    currency: "USD",
    maximumFractionDigits: dollars % 1 === 0 ? 0 : 2
  }).format(dollars);
}

function cents(value, formatted) {
  if (formatted) return formatted;
  if (value === undefined || value === null) return "—";
  return money(Number(value) / 100);
}

function setBusy(nextBusy, message) {
  busy = nextBusy;
  elements.sendButton.disabled = nextBusy;
  elements.restartButton.disabled = nextBusy;
  elements.modeToggle.disabled = nextBusy;
  if (message) elements.apiState.textContent = message;
}

async function api(path = "", options = {}) {
  const response = await fetch(`${API_ROOT}${path}`, {
    headers: { "Content-Type": "application/json", ...(options.headers || {}) },
    ...options
  });

  const body = response.status === 204 ? null : await response.json().catch(() => null);
  if (!response.ok) {
    const error = new Error(first(body?.message, body?.error, `Request failed with ${response.status}`));
    error.status = response.status;
    throw error;
  }
  return body;
}

function sessionId(session) {
  return first(session?.sessionId, session?.id);
}

function clear(element) {
  element.replaceChildren();
}

function textElement(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  node.textContent = text;
  return node;
}

function renderTranscript(session) {
  const messages = asArray(first(session.messages, session.transcript));
  clear(elements.transcript);

  if (messages.length === 0) {
    elements.transcript.appendChild(textElement("div", "loading-card", "The conversation has not started yet."));
    return;
  }

  messages.forEach((message) => {
    const rawRole = String(first(message.role, message.actor, message.kind, "agent")).toLowerCase();
    const role = rawRole.includes("consumer") || rawRole.includes("buyer") || rawRole.includes("user") ? "buyer" : rawRole.includes("supervisor") || rawRole.includes("system") || rawRole.includes("evidence") ? "system" : "agent";
    const roleLabel = rawRole.includes("consumer") ? "Consumer Bot B" : rawRole.includes("provider") ? "Provider Bot A" : rawRole.includes("supervisor") ? "Human supervisor" : role === "buyer" ? "Consumer Bot B" : role === "system" ? "Authoritative system" : "Provider Bot A";
    const card = document.createElement("article");
    card.className = `message ${role}`;
    card.appendChild(textElement("span", "message-role", roleLabel));
    card.appendChild(textElement("p", "", first(message.text, message.message, message.content, "")));
    elements.transcript.appendChild(card);
  });

  elements.transcript.scrollTop = elements.transcript.scrollHeight;
}

function renderNegotiation(session) {
  const contract = first(session.publicContract, {});
  const goal = first(session.buyerGoal, {});
  const commitment = first(session.providerCommitment, {});
  elements.contractSummary.textContent = contract.id
    ? `${contract.assetSku} ${contract.quantityEnvelope} · ${contract.placementGuarantee}`
    : "No public contract";
  elements.goalSummary.textContent = goal.id
    ? `prefer ${goal.preferredQuantity}, min ${goal.minimumAcceptableQuantity} · cap ${first(goal.maximumTotalDisplay, cents(goal.maximumTotalCents))}`
    : "No buyer goal";
  elements.commitmentSummary.textContent = commitment.id
    ? `${commitment.id} · private details redacted`
    : "Pending certified offer";
}

function suggestionText(suggestion) {
  return typeof suggestion === "string" ? suggestion : first(suggestion.text, suggestion.label, suggestion.message, "");
}

function renderSuggestions(session) {
  const suggestions = asArray(first(session.suggestions, session.nextActions)).filter((entry) => suggestionText(entry));
  clear(elements.suggestions);

  suggestions.forEach((suggestion) => {
    const button = textElement("button", "suggestion", suggestionText(suggestion));
    button.type = "button";
    button.addEventListener("click", () => sendMessage(suggestionText(suggestion)));
    elements.suggestions.appendChild(button);
  });

  if (suggestions.length === 0 && !session.issuedOrder) {
    elements.suggestions.appendChild(textElement("span", "empty-state", "No guided action is currently available."));
  }
}

function renderRequest(session) {
  const request = first(session.currentRequest, session.request, {});
  const values = [
    ["Asset", first(request.asset, request.sku, "H100 GPU")],
    ["Quantity", first(request.quantity, "—")],
    ["Term", request.months ? `${request.months} months` : "—"],
    ["Workload", first(request.workload, request.workloadClass, "—")],
    ["Cost center", first(request.costCenter, request.costCentre, "—")]
  ];

  clear(elements.requestRibbon);
  values.forEach(([label, value]) => {
    const wrapper = document.createElement("div");
    wrapper.append(textElement("span", "", label), textElement("strong", "", String(value)));
    elements.requestRibbon.appendChild(wrapper);
  });
}

function allocationCounts(allocation) {
  if (!allocation) return [];
  if (allocation.lines || allocation.zones) {
    return asArray(first(allocation.lines, allocation.zones)).map((line) => ({
      name: first(line.name, line.zone, line.zoneName),
      count: Number(first(line.count, line.quantity, line.allocated, 0)),
      capacity: Number(first(line.capacity, line.available, 0)),
      price: first(line.pricePerGpuMonth, line.unitPrice, line.price),
      priceCents: first(line.pricePerGpuMonthCents, line.unitPriceCents, line.priceCents)
    }));
  }

  const inventoryZones = asArray(activeSession?.inventory?.zones);
  return [allocation.zoneA, allocation.zoneB, allocation.zoneC].map((count, index) => ({
    name: first(inventoryZones[index]?.name, `Zone ${String.fromCharCode(65 + index)}`),
    count: Number(first(count, 0)),
    capacity: Number(first(inventoryZones[index]?.capacity, 0)),
    price: first(inventoryZones[index]?.pricePerGpuMonth, inventoryZones[index]?.price),
    priceCents: first(inventoryZones[index]?.pricePerGpuMonthCents, inventoryZones[index]?.priceCents)
  }));
}

function renderAllocation(session) {
  const allocation = session.allocation;
  const zones = allocationCounts(allocation);
  clear(elements.zoneBars);
  clear(elements.constraintRow);

  if (!allocation || zones.length === 0) {
    elements.zoneBars.appendChild(textElement("div", "empty-state", "Allocation appears after the buyer states a need."));
    elements.allocationStatus.className = "mini-status";
    elements.allocationStatus.textContent = "Waiting";
    return;
  }

  zones.forEach((zone) => {
    const row = document.createElement("div");
    row.className = "zone-row";
    row.appendChild(textElement("span", "zone-name", zone.name || "Zone"));

    const track = document.createElement("div");
    track.className = "zone-track";
    const fill = document.createElement("div");
    fill.className = "zone-fill";
    const requested = Number(first(session.currentRequest?.quantity, session.request?.quantity, 1));
    fill.style.width = `${Math.min(100, requested > 0 ? (zone.count / requested) * 100 : 0)}%`;
    track.appendChild(fill);
    row.appendChild(track);

    const value = textElement("span", "zone-value", "");
    value.append(textElement("strong", "", String(zone.count)), document.createTextNode(" GPUs"));
    row.appendChild(value);
    elements.zoneBars.appendChild(row);
  });

  const feasible = first(allocation.feasible, allocation.isFeasible, true);
  const optimal = first(allocation.optimal, allocation.isOptimal, true);
  elements.allocationStatus.className = `mini-status ${feasible && optimal ? "ready" : "failed"}`;
  elements.allocationStatus.textContent = feasible && optimal ? "Certified" : "Rejected";

  [
    ["Exact quantity", feasible],
    ["Committed private state", feasible],
    ["20–50% per zone", feasible],
    ["Certified minimum", optimal]
  ].forEach(([label, pass]) => elements.constraintRow.appendChild(textElement("span", `constraint-chip${pass ? "" : " failed"}`, label)));
}

function renderCost(session) {
  const quote = first(session.quote, session.currentQuote, {});
  const formatted = quote.formatted || {};
  const computeCents = first(quote.computeTermCostCents, quote.computeCostCents);
  const storageCents = first(quote.storageTermCostCents, quote.storageCostCents);
  const discountCents = first(quote.discountCents, quote.discountAmountCents);
  const totalCents = first(quote.totalCents, quote.totalTermCostCents, quote.netTotalCents);
  const compute = first(computeCents, quote.computeTermCost, quote.computeCost);
  const storage = first(storageCents, quote.storageTermCost, quote.storageCost);
  const discount = first(discountCents, quote.discount, quote.discountAmount);
  const total = first(totalCents, quote.total, quote.totalTermCost, quote.netTotal);

  elements.totalCost.textContent = totalCents === undefined
    ? money(total, first(formatted.total, quote.totalFormatted))
    : cents(totalCents, first(formatted.total, quote.totalFormatted));
  clear(elements.costLines);
  [
    ["Compute", computeCents === undefined ? money(compute, first(formatted.computeTermCost, quote.computeTermCostFormatted)) : cents(computeCents, first(formatted.computeTermCost, quote.computeTermCostFormatted)), false],
    ["Storage", storageCents === undefined ? money(storage, first(formatted.storageTermCost, quote.storageTermCostFormatted)) : cents(storageCents, first(formatted.storageTermCost, quote.storageTermCostFormatted)), false],
    ["Volume + term discount", discount === undefined ? "—" : `−${discountCents === undefined ? money(discount, first(formatted.discount, quote.discountFormatted)) : cents(discountCents, first(formatted.discount, quote.discountFormatted))}`, true]
  ].forEach(([label, value, discountLine]) => {
    const row = document.createElement("div");
    if (discountLine) row.className = "discount-line";
    row.append(textElement("dt", "", label), textElement("dd", "", value));
    elements.costLines.appendChild(row);
  });
}

function evidenceStatus(entry) {
  const raw = String(first(entry.status, entry.state, entry.outcome, "pending")).toLowerCase();
  if (raw.includes("reuse")) return "reused";
  if (["valid", "active", "satisfied", "accepted", "new", "ready", "passed", "issued", "consumed"].some((part) => raw.includes(part))) return "satisfied";
  if (["stale", "invalid", "invalidated", "failed", "rejected"].some((part) => raw.includes(part))) return raw.includes("stale") || raw.includes("invalidat") ? "stale" : "failed";
  return "pending";
}

function renderEvidence(session) {
  const order = { allocation: 0, quote: 1, budget: 2, security: 3, approval: 4, residency: 5 };
  const evidence = asArray(first(session.evidenceGraph, session.evidence, session.evidenceNodes))
    .sort((left, right) => (order[String(left.kind).toLowerCase()] ?? 99) - (order[String(right.kind).toLowerCase()] ?? 99));
  clear(elements.evidenceFlow);

  if (evidence.length === 0) {
    elements.evidenceFlow.appendChild(textElement("div", "empty-state", "The graph will show exactly which evidence survives each amendment."));
    return;
  }

  evidence.forEach((entry) => {
    const status = evidenceStatus(entry);
    const rawStatus = String(first(entry.status, entry.state, entry.outcome, "pending")).toLowerCase();
    const statusLabel = rawStatus === "active" ? "new" : rawStatus;
    const kind = first(entry.kind, entry.type, "evidence");
    const node = document.createElement("article");
    node.className = `evidence-node ${status}`;
    node.title = first(entry.subjectKey, entry.subject, "");
    node.appendChild(textElement("span", "evidence-kind", `${kind} · ${statusLabel}`));
    node.appendChild(textElement("strong", "evidence-label", first(entry.label, entry.name, entry.id, "Evidence")));
    const reason = first(entry.reason, entry.summary, entry.source, entry.message, status);
    node.appendChild(textElement("small", "evidence-reason", reason));
    elements.evidenceFlow.appendChild(node);
  });

  if (session.ready || session.issuedOrder) {
    const readyNode = document.createElement("article");
    readyNode.className = `evidence-node ${session.issuedOrder ? "satisfied" : "satisfied"}`;
    readyNode.append(textElement("span", "evidence-kind", session.issuedOrder ? "issued" : "dependent result"));
    readyNode.append(textElement("strong", "evidence-label", session.issuedOrder ? "Purchase order" : "SettledAgreement"));
    readyNode.append(textElement("small", "evidence-reason", session.issuedOrder ? "Supervisor authorized; reservation consumed exactly once" : "Provider certificate and buyer acceptance compose"));
    elements.evidenceFlow.appendChild(readyNode);
  }
}

function comparisonEntries(session) {
  const comparisons = first(session.comparisons, session.validation, {});
  return [
    ["Schema", first(comparisons.jsonSchema, comparisons.schema), "Shape and local bounds"],
    ["Procedural", first(comparisons.procedural, comparisons.customCode), "Generator + validator"],
    ["OPA / Rego", first(comparisons.opa, comparisons.rules), "Policy decision"],
    ["Dependent F*", first(comparisons.dependentTypes, comparisons.fStar, comparisons.fstar), "Constructible authority"]
  ];
}

function renderComparisons(session) {
  clear(elements.comparisonGrid);
  comparisonEntries(session).forEach(([label, result, fallback], index) => {
    const accepted = first(result?.accepted, result?.allow, result?.valid, result?.constructible);
    const status = normalizeStatus(first(result?.status, result?.outcome, accepted));
    const lane = document.createElement("article");
    lane.className = `comparison-lane ${status}${index === 3 ? " featured" : ""}`;
    lane.append(textElement("span", "", label));
    lane.append(textElement("strong", "", status === "accepted" ? (index === 3 ? "Constructible" : "Accepted") : status === "rejected" ? "Rejected" : "Waiting"));
    lane.append(textElement("p", "", first(result?.summary, result?.message, result?.reason, fallback)));
    elements.comparisonGrid.appendChild(lane);
  });
}

function renderReadiness(session) {
  const issued = Boolean(session.issuedOrder);
  const ready = Boolean(first(session.ready, session.purchaseOrderReady, session.isReady));
  const rejected = first(session.comparisons?.dependentTypes?.accepted, session.comparisons?.fStar?.accepted) === false;
  elements.readiness.className = `readiness-badge ${issued ? "issued" : ready ? "ready" : rejected ? "failed" : "waiting"}`;
  elements.readiness.textContent = issued ? "Supervisor-authorized order issued" : ready ? "Settled · awaiting supervisor" : rejected ? "Buyer counteroffer required" : "Awaiting certified offer";
}

function auditValue(session, kind) {
  const audit = first(session.audit, {});
  if (kind === "fstar") return first(audit.generatedFStar, audit.fStarModule, session.generatedFStar, "No generated F* module yet.");
  if (kind === "checker") return first(audit.checkerOutput, audit.fStarCheckerOutput, "No checker output yet.");
  if (kind === "opa") return JSON.stringify(first(audit.opa, audit.opaDecision, session.comparisons?.opa, {}), null, 2);
  return JSON.stringify(first(audit.snapshot, audit.canonicalSnapshot, session.snapshot, session), null, 2);
}

function renderAudit(session) {
  elements.auditOutput.textContent = auditValue(session, auditKind);
}

function render(session) {
  activeSession = session;
  sessionMode = first(session.mode, sessionMode);
  elements.apiDot.className = "live-dot ok";
  elements.modeToggle.textContent = sessionMode === "live" ? "Live parser" : "Offline parser";
  elements.apiState.textContent = session.issuedOrder
    ? "The checked order was issued from an exact evidence bundle."
    : sessionMode === "live"
      ? "Live event parsing is enabled; computation and evidence remain deterministic."
      : "Guided session is ready. Every result below comes from the current immutable revision.";
  elements.revisionChip.textContent = `Revision ${first(session.revision, session.currentRevision, "—")}`;
  renderTranscript(session);
  renderSuggestions(session);
  renderNegotiation(session);
  renderRequest(session);
  renderAllocation(session);
  renderCost(session);
  renderEvidence(session);
  renderComparisons(session);
  renderReadiness(session);
  renderAudit(session);
}

async function createSession() {
  if (busy) return;
  setBusy(true, "Starting a guided purchase…");
  try {
    const session = await api("", { method: "POST", body: JSON.stringify({ mode: sessionMode }) });
    render(session);
  } catch (error) {
    elements.apiDot.className = "live-dot error";
    elements.apiState.textContent = `Could not start the purchasing demo: ${error.message}`;
    elements.transcript.replaceChildren(textElement("div", "loading-card", "The purchasing API is not available yet."));
  } finally {
    setBusy(false);
  }
}

async function sendMessage(text) {
  const id = sessionId(activeSession);
  const trimmed = String(text || "").trim();
  if (!id || !trimmed || busy) return;
  setBusy(true, "Checking the amended purchase and recomposing evidence…");
  try {
    const session = await api(`/${encodeURIComponent(id)}/messages`, {
      method: "POST",
      body: JSON.stringify({ text: trimmed })
    });
    elements.input.value = "";
    render(session);
  } catch (error) {
    elements.apiDot.className = "live-dot error";
    elements.apiState.textContent = error.message;
  } finally {
    setBusy(false);
  }
}

elements.form.addEventListener("submit", (event) => {
  event.preventDefault();
  sendMessage(elements.input.value);
});

elements.restartButton.addEventListener("click", async () => {
  const id = sessionId(activeSession);
  if (id) await api(`/${encodeURIComponent(id)}`, { method: "DELETE" }).catch(() => null);
  activeSession = null;
  createSession();
});

elements.modeToggle.addEventListener("click", async () => {
  if (busy) return;
  const id = sessionId(activeSession);
  if (id) await api(`/${encodeURIComponent(id)}`, { method: "DELETE" }).catch(() => null);
  activeSession = null;
  sessionMode = sessionMode === "live" ? "guided" : "live";
  createSession();
});

document.querySelectorAll(".audit-tab").forEach((tab) => {
  tab.addEventListener("click", () => {
    auditKind = tab.dataset.audit;
    document.querySelectorAll(".audit-tab").forEach((entry) => entry.classList.toggle("active", entry === tab));
    if (activeSession) renderAudit(activeSession);
  });
});

createSession();
