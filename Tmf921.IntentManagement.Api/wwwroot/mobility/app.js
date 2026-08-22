const api = "/api/mobility/v1";
let model = null;
let current = null;
const $ = id => document.getElementById(id);
const money = cents => new Intl.NumberFormat("en-US",{style:"currency",currency:"USD"}).format(cents/100);
const short = value => value ? `${value.slice(0,16)}…${value.slice(-8)}` : "—";

async function request(path, options={}) {
  const response = await fetch(path,{headers:{"Content-Type":"application/json"},...options});
  const body = await response.json().catch(()=>({}));
  if(!response.ok) throw new Error(body.message || body.code || `HTTP ${response.status}`);
  return body;
}

function chooseCurrent() {
  const live = [...(model?.agreements || [])].sort((a,b)=>b.revision-a.revision);
  current = live[0] || null;
}

function render() {
  chooseCurrent();
  $("capacity").textContent = model ? `${model.capacityRemaining} shuttles` : "—";
  if(!current){ renderEmpty(); return; }
  $("revision").textContent = `R${current.revision}`;
  $("state").textContent = current.state;
  $("a2a").textContent = current.a2aState;
  $("price").textContent = money(current.offer.totalCents);
  $("contract-title").textContent = `${current.offer.vehicleCount} shuttles · ${current.offer.roadsideDeviceCount} roadside devices`;
  $("offer-digest").textContent = current.offer.offerDigest;
  $("proof-digest").textContent = current.proof?.moduleHash || "—";
  $("proof-badge").textContent = current.proof?.accepted ? "F* verified" : "not checked";
  $("proof-badge").className = `status-badge ${current.proof?.accepted ? "ok" : ""}`;
  const terms = [
    ["Latency",`${current.offer.maxLatencyMs} ms max`],
    ["Reporting",`${current.offer.reportingIntervalMinutes} min`],
    ["Emergency traffic",current.offer.preserveEmergencyTraffic?"preserved":"not preserved"],
    ["Transit priority",current.offer.transitPriorityCoordination?"coordinated":"off"],
    ["Provider signature",current.offer.providerSignature.algorithm],
    ["Contract hash",short(current.offer.termsDigest)]
  ];
  $("terms").innerHTML = terms.map(([k,v])=>`<div class="term"><span>${k}</span><b>${v}</b></div>`).join("");
  const allEvents = (model.agreements||[]).flatMap(a=>a.timeline.map(e=>({...e,revision:a.revision,taskId:a.taskId}))).sort((a,b)=>new Date(a.at)-new Date(b.at));
  $("timeline").innerHTML = allEvents.length ? allEvents.map(e=>{
    const provider=e.actor.includes("CivicLink");
    return `<article class="event ${provider?"provider":"fleet"}"><span>R${e.revision} · ${e.state}</span><p>${e.summary}</p><code>${e.a2aState} · ${e.taskId}</code></article>`;
  }).join("") : `<p class="empty">No agent messages yet.</p>`;
  $("evidence").innerHTML = current.evidence.map(e=>`<article class="evidence ${e.reusedFromRevision?"reuse":""}"><header><b>${e.kind}</b><em>${e.reusedFromRevision?`reused from R${e.reusedFromRevision}`:"fresh"}</em></header><small>${e.source}</small><small>${short(e.subjectDigest)}</small></article>`).join("");
  const committed = current.reservation;
  $("reservation").hidden = !committed;
  if(committed){
    $("reservation-text").textContent = `${committed.vehicleCount} shuttles and ${committed.roadsideDeviceCount} devices reserved for ${money(committed.totalCents)}.`;
    $("reservation-id").textContent = committed.id;
  }
  updateButtons();
}

function renderEmpty(){
  ["revision","state","a2a","price"].forEach(id=>$(id).textContent="—");
  $("timeline").innerHTML=`<p class="empty">No agent messages yet.</p>`;
  $("terms").innerHTML=""; $("evidence").innerHTML=""; $("reservation").hidden=true; updateButtons();
}

function updateButtons(){
  document.querySelectorAll("[data-action]").forEach(button=>{
    const action=button.dataset.action;
    let enabled=action==="reset";
    if(current){
      if(action==="verify") enabled=current.state==="OfferIssued";
      if(action==="vehicles") enabled=current.revision===1 && ["OfferIssued","OfferVerified"].includes(current.state);
      if(action==="priority") enabled=current.revision===2 && ["OfferIssued","OfferVerified"].includes(current.state);
      if(action==="accept") enabled=current.revision===3 && current.state==="OfferVerified";
      if(action==="commit") enabled=current.state==="AcceptanceSigned";
    }
    button.disabled=!enabled;
  });
}

async function act(action){
  $("notice").textContent="Agents are processing the exact revision…";
  try{
    if(action==="reset") model=await request(`${api}/demo/reset`,{method:"POST"});
    else if(action==="verify") await request(`${api}/agreements/${current.taskId}/verify`,{method:"POST"});
    else if(action==="accept") await request(`${api}/agreements/${current.taskId}/accept`,{method:"POST"});
    else if(action==="commit") await request(`${api}/agreements/${current.taskId}/commit`,{method:"POST"});
    else if(action==="vehicles") await request(`${api}/agreements/${current.taskId}/amendments`,{method:"POST",body:JSON.stringify({vehicleCount:60,budgetReservationCents:900000})});
    else if(action==="priority") await request(`${api}/agreements/${current.taskId}/amendments`,{method:"POST",body:JSON.stringify({transitPriorityCoordination:true,cityMandateId:"MCTD-STADIUM-2026-0918"})});
    model=await request(`${api}/demo`);
    $("notice").textContent=action==="reset"?"Revision 1 offer issued. Verify it or amend the request.":"Action complete. The next admissible step is now enabled.";
    render();
  }catch(error){ $("notice").textContent=error.message; }
}

document.querySelectorAll("[data-action]").forEach(button=>button.addEventListener("click",()=>act(button.dataset.action)));
request(`${api}/demo`).then(value=>{model=value;render();if(!value.agreements.length) act("reset");}).catch(()=>renderEmpty());
