#!/usr/bin/env bash
set -euo pipefail

: "${HF_TOKEN_B64:?HF_TOKEN_B64 protected parameter is required}"
: "${SAS_TOKEN_B64:?SAS_TOKEN_B64 protected parameter is required}"

export HF_TOKEN_B64 SAS_TOKEN_B64

python3 - <<'PY'
import base64
import hashlib
import json
import mimetypes
import os
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ET

CONTAINER = "models"
BLOCK_SIZE = 32 * 1024 * 1024
MAX_RETRIES = 7
AZURE_VERSION = "2023-11-03"

MODELS = [
    {
        "repo": "google/gemma-4-26B-A4B-it",
        "revision": "5305c1e72ea29c01f31a81230d52b375ba88b409",
        "prefix": "gemma-4-26B-A4B-it",
        "files": [
            (".eval_results/mmmu_pro.yaml", 186),
            (".gitattributes", 1708),
            ("chat_template.jinja", 17466),
            ("config.json", 3815),
            ("generation_config.json", 208),
            ("model.safetensors.index.json", 103196),
            ("model-00001-of-00002.safetensors", 49907246508),
            ("model-00002-of-00002.safetensors", 1704763408),
            ("processor_config.json", 1689),
            ("README.md", 27190),
            ("tokenizer.json", 32169626),
            ("tokenizer_config.json", 2095),
        ],
    },
    {
        "repo": "google/gemma-4-26B-A4B-it-assistant",
        "revision": "d8888482e6d3cc4637fa8b25c1033cd3573b88ba",
        "prefix": "gemma-4-26B-A4B-it-assistant",
        "files": [
            (".gitattributes", 1570),
            ("config.json", 2315),
            ("generation_config.json", 307),
            ("model.safetensors", 839427840),
            ("README.md", 29108),
            ("tokenizer.json", 32169440),
            ("tokenizer_config.json", 822),
        ],
    },
]


def parse_connection_string(value):
    parts = {}
    for segment in value.split(";"):
        if "=" in segment:
            key, item = segment.split("=", 1)
            parts[key] = item
    endpoint = parts.get("BlobEndpoint")
    sas = parts.get("SharedAccessSignature")
    if not endpoint or not sas:
        raise RuntimeError("SAS_TOKEN must be a SAS connection string with BlobEndpoint")
    return endpoint.rstrip("/"), sas.lstrip("?")


SAS_CONNECTION = base64.b64decode(os.environ["SAS_TOKEN_B64"], validate=True).decode("utf-8")
HF_TOKEN = base64.b64decode(os.environ["HF_TOKEN_B64"], validate=True).decode("utf-8")
BLOB_ENDPOINT, SAS_QUERY = parse_connection_string(SAS_CONNECTION)


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


NO_REDIRECT = urllib.request.build_opener(NoRedirect)


def request_with_retry(request_factory, expected=(200, 201, 202), label="request"):
    last_error = None
    for attempt in range(1, MAX_RETRIES + 1):
        try:
            response = urllib.request.urlopen(request_factory(), timeout=180)
            if response.status not in expected:
                raise RuntimeError(f"unexpected HTTP {response.status}")
            return response
        except (urllib.error.URLError, urllib.error.HTTPError, TimeoutError, OSError, RuntimeError) as exc:
            last_error = exc
            if isinstance(exc, urllib.error.HTTPError) and exc.code not in (408, 429, 500, 502, 503, 504):
                raise
            if attempt == MAX_RETRIES:
                break
            delay = min(60, 2 ** (attempt - 1))
            print(f"RETRY {label} attempt={attempt} delay={delay}s", flush=True)
            time.sleep(delay)
    raise RuntimeError(f"{label} failed after {MAX_RETRIES} attempts: {type(last_error).__name__}")


def resolve_hf(repo, revision, path):
    encoded_path = "/".join(urllib.parse.quote(piece, safe="") for piece in path.split("/"))
    url = f"https://huggingface.co/{repo}/resolve/{revision}/{encoded_path}"
    linked_etag = None
    for _ in range(8):
        headers = {"User-Agent": "kineticedge-model-stream/1.0"}
        if urllib.parse.urlparse(url).hostname == "huggingface.co":
            headers["Authorization"] = f"Bearer {HF_TOKEN}"
        request = urllib.request.Request(url, headers=headers, method="GET")
        try:
            response = NO_REDIRECT.open(request, timeout=180)
            return response.geturl(), linked_etag, response
        except urllib.error.HTTPError as exc:
            if exc.code not in (301, 302, 303, 307, 308):
                raise
            linked_etag = exc.headers.get("X-Linked-Etag", linked_etag)
            location = exc.headers.get("Location")
            if not location:
                raise RuntimeError("Hugging Face redirect lacked Location")
            url = urllib.parse.urljoin(url, location)
    raise RuntimeError("too many Hugging Face redirects")


def azure_url(blob_name, extra_query=None):
    encoded = "/".join(urllib.parse.quote(piece, safe="") for piece in blob_name.split("/"))
    query = SAS_QUERY if not extra_query else f"{extra_query}&{SAS_QUERY}"
    return f"{BLOB_ENDPOINT}/{CONTAINER}/{encoded}?{query}"


def azure_headers():
    return {"x-ms-version": AZURE_VERSION, "x-ms-date": time.strftime("%a, %d %b %Y %H:%M:%S GMT", time.gmtime())}


def target_head(blob_name):
    req = urllib.request.Request(azure_url(blob_name), headers=azure_headers(), method="HEAD")
    try:
        return urllib.request.urlopen(req, timeout=60)
    except urllib.error.HTTPError as exc:
        if exc.code == 404:
            return None
        raise


def stage_block(blob_name, block_id, data):
    block_id_encoded = urllib.parse.quote(base64.b64encode(block_id.encode("ascii")).decode("ascii"), safe="")
    url = azure_url(blob_name, f"comp=block&blockid={block_id_encoded}")

    def factory():
        headers = azure_headers()
        headers["Content-Length"] = str(len(data))
        return urllib.request.Request(url, data=data, headers=headers, method="PUT")

    response = request_with_retry(factory, expected=(201,), label=f"stage {blob_name} block={block_id}")
    response.close()


def commit_blocks(blob_name, block_ids, metadata, content_type):
    root = ET.Element("BlockList")
    for block_id in block_ids:
        ET.SubElement(root, "Latest").text = base64.b64encode(block_id.encode("ascii")).decode("ascii")
    payload = ET.tostring(root, encoding="utf-8", xml_declaration=True)
    url = azure_url(blob_name, "comp=blocklist")

    def factory():
        headers = azure_headers()
        headers.update({
            "Content-Length": str(len(payload)),
            "Content-Type": "application/xml",
            "x-ms-blob-content-type": content_type,
        })
        for key, value in metadata.items():
            headers[f"x-ms-meta-{key}"] = value
        return urllib.request.Request(url, data=payload, headers=headers, method="PUT")

    response = request_with_retry(factory, expected=(201,), label=f"commit {blob_name}")
    response.close()


def stream_file(model, path, expected_size):
    blob_name = f"{model['prefix']}/{path}"
    existing = target_head(blob_name)
    if existing is not None:
        size_ok = int(existing.headers.get("Content-Length", "-1")) == expected_size
        revision_ok = existing.headers.get("x-ms-meta-hfrevision") == model["revision"]
        existing.close()
        if size_ok and revision_ok:
            print(f"SKIP {blob_name} bytes={expected_size} revision={model['revision']}", flush=True)
            return {"blob": blob_name, "bytes": expected_size, "status": "skipped"}
        raise RuntimeError(f"conflicting blob already exists: {blob_name}")

    print(f"START {blob_name} bytes={expected_size}", flush=True)
    source_url, linked_etag, response = resolve_hf(model["repo"], model["revision"], path)
    hasher = hashlib.sha256()
    block_ids = []
    total = 0
    block_index = 0

    try:
        while total < expected_size:
            wanted = min(BLOCK_SIZE, expected_size - total)
            data = response.read(wanted)
            if not data:
                raise RuntimeError(f"source ended at {total} of {expected_size} bytes")
            while len(data) < wanted:
                more = response.read(wanted - len(data))
                if not more:
                    raise RuntimeError(f"source ended at {total + len(data)} of {expected_size} bytes")
                data += more
            block_id = f"{block_index:08d}"
            stage_block(blob_name, block_id, data)
            hasher.update(data)
            block_ids.append(block_id)
            total += len(data)
            block_index += 1
            if block_index == 1 or block_index % 32 == 0 or total == expected_size:
                pct = total * 100.0 / expected_size
                print(f"PROGRESS {blob_name} bytes={total}/{expected_size} pct={pct:.1f}", flush=True)
    finally:
        response.close()

    digest = hasher.hexdigest()
    expected_digest = linked_etag.strip('"') if linked_etag else None
    if expected_digest and len(expected_digest) == 64 and expected_digest.lower() != digest:
        raise RuntimeError(f"source SHA-256 mismatch for {blob_name}")

    content_type = mimetypes.guess_type(path)[0] or "application/octet-stream"
    metadata = {
        "hfrepo": model["repo"],
        "hfrevision": model["revision"],
        "sha256": digest,
    }
    commit_blocks(blob_name, block_ids, metadata, content_type)

    remote = target_head(blob_name)
    if remote is None:
        raise RuntimeError(f"committed blob not found: {blob_name}")
    remote_size = int(remote.headers.get("Content-Length", "-1"))
    remote_sha = remote.headers.get("x-ms-meta-sha256")
    remote_revision = remote.headers.get("x-ms-meta-hfrevision")
    remote.close()
    if remote_size != expected_size or remote_sha != digest or remote_revision != model["revision"]:
        raise RuntimeError(f"remote verification failed: {blob_name}")

    print(f"DONE {blob_name} bytes={expected_size} sha256={digest}", flush=True)
    return {"blob": blob_name, "bytes": expected_size, "sha256": digest, "status": "uploaded"}


def main():
    results = []
    started = time.time()
    for model in MODELS:
        for path, expected_size in model["files"]:
            results.append(stream_file(model, path, expected_size))
    summary = {
        "status": "complete",
        "files": len(results),
        "bytes": sum(item["bytes"] for item in results),
        "uploaded": sum(item["status"] == "uploaded" for item in results),
        "skipped": sum(item["status"] == "skipped" for item in results),
        "elapsed_seconds": round(time.time() - started, 1),
    }
    print("SUMMARY " + json.dumps(summary, sort_keys=True), flush=True)


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        print(f"FAILED {type(exc).__name__}: {exc}", file=sys.stderr, flush=True)
        raise
PY
