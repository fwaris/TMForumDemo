#!/usr/bin/env bash

# Reproduce the verified cloud-purchasing evaluation and freeze its evidence.
# The guided API path is offline: the LLM is not called and chat claims cannot
# mint authoritative evidence. The first run may download pinned tool binaries
# into the ignored .tools directory.

set -u
umask 022

SCRIPT_DIR=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
REPO_ROOT=$(CDPATH= cd -- "$SCRIPT_DIR/.." && pwd)
EVALUATION_DIR="$REPO_ROOT/docs/icnp2026_submission/evaluation"
MANIFEST_PATH="$EVALUATION_DIR/purchasing_manifest.json"
TEST_PROJECT="$REPO_ROOT/Tmf921.IntentManagement.Api.Tests/Tmf921.IntentManagement.Api.Tests.fsproj"
API_PROJECT="$REPO_ROOT/Tmf921.IntentManagement.Api/Tmf921.IntentManagement.Api.fsproj"
POLICY_DIR="$REPO_ROOT/Tmf921.IntentManagement.Api/PurchasingPolicies"
FSTAR_BASE_DIR="$REPO_ROOT/Tmf921.IntentManagement.Api/FStar"
FSTAR_PURCHASING_DIR="$FSTAR_BASE_DIR/Purchasing"
FSTAR_DEMO_DIR="$REPO_ROOT/Tmf921.IntentManagement.Api/FStarDemo"
FSTAR_PURCHASING_DEMO_DIR="$FSTAR_DEMO_DIR/Purchasing"
FSTAR_MODEL="$FSTAR_PURCHASING_DIR/VerifiedCloudPurchasing.fst"
FSTAR_SUCCESS="$FSTAR_PURCHASING_DEMO_DIR/VerifiedCloudPurchasing.Success.fst"

FSTAR_VERSION=2025.12.15
Z3_VERSION=4.13.3
OPA_VERSION=1.17.0
BOOTSTRAP_TOOLS=${PURCHASING_EVAL_BOOTSTRAP_TOOLS:-1}
API_PORT=${PURCHASING_EVAL_PORT:-5087}
API_BASE_URL="http://127.0.0.1:$API_PORT"

mkdir -p "$EVALUATION_DIR"
WORK_DIR=$(mktemp -d "${TMPDIR:-/tmp}/tmf921-purchasing-eval.XXXXXX")
STEP_ROWS="$WORK_DIR/steps.ndjson"
API_ROWS="$WORK_DIR/api.ndjson"
SOURCE_ROWS="$WORK_DIR/sources.ndjson"
GIT_STATUS_FILE="$WORK_DIR/git-status.txt"
API_LOG="$WORK_DIR/api-server.log"
FAILURE_COUNT=0
API_PID=
API_START_MS=0

: > "$STEP_ROWS"
: > "$API_ROWS"
: > "$SOURCE_ROWS"
: > "$API_LOG"
printf 'null\n' > "$WORK_DIR/api-q1.json"
printf 'null\n' > "$WORK_DIR/api-q2.json"
printf 'null\n' > "$WORK_DIR/api-regulated.json"
printf 'null\n' > "$WORK_DIR/api-confirm.json"

cleanup() {
  if [[ -n "$API_PID" ]] && kill -0 "$API_PID" 2>/dev/null; then
    kill "$API_PID" 2>/dev/null || true
    wait "$API_PID" 2>/dev/null || true
  fi
  rm -rf "$WORK_DIR"
}
trap cleanup EXIT INT TERM

now_ms() {
  perl -MTime::HiRes=time -e 'printf "%.0f\n", time() * 1000'
}

sha256_file() {
  local path=$1
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "$path" | awk '{print $1}'
  else
    shasum -a 256 "$path" | awk '{print $1}'
  fi
}

relative_path() {
  local path=$1
  case "$path" in
    "$REPO_ROOT"/*) printf '%s\n' "${path#"$REPO_ROOT/"}" ;;
    *) printf '%s\n' "$path" ;;
  esac
}

require_command() {
  if ! command -v "$1" >/dev/null 2>&1; then
    printf 'Required command is unavailable: %s\n' "$1" >&2
    exit 2
  fi
}

record_step() {
  local id=$1
  local category=$2
  local expectation=$3
  local command_text=$4
  local exit_code=$5
  local duration_ms=$6
  local passed=$7
  local output_file=$8
  local output_sha
  output_sha=$(sha256_file "$output_file")

  jq -cn \
    --arg id "$id" \
    --arg category "$category" \
    --arg expectation "$expectation" \
    --arg command "$command_text" \
    --argjson exitCode "$exit_code" \
    --argjson durationMs "$duration_ms" \
    --argjson passed "$passed" \
    --arg outputSha256 "$output_sha" \
    --rawfile output "$output_file" \
    '{id:$id, category:$category, expectation:$expectation, command:$command,
      exitCode:$exitCode, durationMs:$durationMs, passed:$passed,
      outputSha256:$outputSha256, output:$output}' >> "$STEP_ROWS"
}

run_step() {
  local id=$1
  local category=$2
  local expectation=$3
  local command_text=$4
  shift 4
  local output_file="$WORK_DIR/step-$id.log"
  local start_ms end_ms duration_ms exit_code passed

  printf '[%s] %s\n' "$id" "$command_text"
  start_ms=$(now_ms)
  "$@" > "$output_file" 2>&1
  exit_code=$?
  end_ms=$(now_ms)
  duration_ms=$((end_ms - start_ms))
  passed=false

  case "$expectation" in
    success)
      [[ $exit_code -eq 0 ]] && passed=true
      ;;
    verification-failure)
      if [[ $exit_code -ne 0 ]] \
         && [[ -s "$output_file" ]] \
         && grep -Eqi 'error|subtyping|could not prove|assertion|expected type' "$output_file" \
         && ! grep -Eqi 'failed to resolve module|no such file or directory|unknown option|unrecognized option|internal error|cannot start' "$output_file"; then
        passed=true
      fi
      ;;
    *)
      printf 'Unknown step expectation: %s\n' "$expectation" >&2
      ;;
  esac

  record_step "$id" "$category" "$expectation" "$command_text" "$exit_code" "$duration_ms" "$passed" "$output_file"

  if [[ "$passed" == true ]]; then
    printf '[%s] passed in %s ms\n' "$id" "$duration_ms"
    return 0
  fi

  FAILURE_COUNT=$((FAILURE_COUNT + 1))
  printf '[%s] FAILED (exit %s, %s ms)\n' "$id" "$exit_code" "$duration_ms" >&2
  sed -n '1,160p' "$output_file" >&2
  return 1
}

fstar_matches_pin() {
  local executable=$1
  [[ -x "$executable" ]] && "$executable" --version 2>&1 | grep -Fq "F* $FSTAR_VERSION"
}

bootstrap_fstar() {
  local platform asset expected_sha url archive extract_root found package_root install_root stage_root actual_sha
  platform="$(uname -s)-$(uname -m)"

  case "$platform" in
    Darwin-arm64)
      asset="fstar-v$FSTAR_VERSION-Darwin-arm64.tar.gz"
      expected_sha="9477eaa78112e72453eda39d8881ac5fb12c2ffe67e54a9b8db2cd4fa4761202"
      ;;
    Linux-x86_64)
      asset="fstar-v$FSTAR_VERSION-Linux-x86_64.tar.gz"
      expected_sha="d175809ba0fbdacad871fa7ba049d966d1c12aee0c52b7c0c35d30a5a649ffd8"
      ;;
    *)
      printf 'No pinned F* bootstrap asset is defined for %s. Set PURCHASING_FSTAR_EXE.\n' "$platform" >&2
      return 1
      ;;
  esac

  url="https://github.com/FStarLang/FStar/releases/download/v$FSTAR_VERSION/$asset"
  archive="$WORK_DIR/$asset"
  extract_root="$WORK_DIR/fstar-extract"
  install_root="$REPO_ROOT/.tools/fstar-$FSTAR_VERSION"
  stage_root="$REPO_ROOT/.tools/.fstar-$FSTAR_VERSION-stage-$$"

  printf 'Downloading pinned F* %s from %s\n' "$FSTAR_VERSION" "$url"
  curl -fsSL "$url" -o "$archive" || return 1
  actual_sha=$(sha256_file "$archive")
  if [[ "$actual_sha" != "$expected_sha" ]]; then
    printf 'F* archive checksum mismatch: expected %s, got %s\n' "$expected_sha" "$actual_sha" >&2
    return 1
  fi

  mkdir -p "$extract_root"
  tar -xzf "$archive" -C "$extract_root" || return 1
  found=$(find "$extract_root" -type f -path '*/bin/fstar.exe' -print | head -n 1)
  if [[ -z "$found" ]]; then
    printf 'Pinned F* archive did not contain bin/fstar.exe.\n' >&2
    return 1
  fi

  package_root=$(CDPATH= cd -- "$(dirname -- "$found")/.." && pwd)
  if [[ -e "$install_root" ]]; then
    printf 'Existing %s is not the pinned executable; refusing to replace it automatically.\n' "$install_root" >&2
    return 1
  fi

  mkdir -p "$(dirname -- "$stage_root")" "$stage_root"
  cp -R "$package_root"/. "$stage_root"/
  mv "$stage_root" "$install_root"
  FSTAR_BOOTSTRAP_URL="$url"
  FSTAR_BOOTSTRAP_SHA256="$actual_sha"
  return 0
}

locate_fstar() {
  local candidate
  local candidates=(
    "${PURCHASING_FSTAR_EXE:-}"
    "${TMF921_FSTAR_EXE:-}"
    "${FSTAR_EXE:-}"
    "$REPO_ROOT/.tools/fstar-$FSTAR_VERSION/bin/fstar.exe"
    "$REPO_ROOT/.tools/fstar/bin/fstar.exe"
  )

  if command -v fstar.exe >/dev/null 2>&1; then
    candidates+=("$(command -v fstar.exe)")
  fi

  for candidate in "${candidates[@]}"; do
    if [[ -n "$candidate" ]] && fstar_matches_pin "$candidate"; then
      FSTAR_EXE_PATH=$(CDPATH= cd -- "$(dirname -- "$candidate")" && pwd)/$(basename -- "$candidate")
      FSTAR_SOURCE=located
      return 0
    fi
  done

  if [[ "$BOOTSTRAP_TOOLS" != 1 ]]; then
    printf 'Pinned F* %s was not found. Set PURCHASING_FSTAR_EXE or enable tool bootstrap.\n' "$FSTAR_VERSION" >&2
    return 1
  fi

  bootstrap_fstar || return 1
  candidate="$REPO_ROOT/.tools/fstar-$FSTAR_VERSION/bin/fstar.exe"
  if ! fstar_matches_pin "$candidate"; then
    printf 'Bootstrapped F* does not report the pinned version %s.\n' "$FSTAR_VERSION" >&2
    return 1
  fi
  FSTAR_EXE_PATH="$candidate"
  FSTAR_SOURCE=bootstrapped
}

locate_opa() {
  local candidate
  local candidates=(
    "${PURCHASING_OPA_EXE:-}"
    "${OPA_EXE:-}"
    "$REPO_ROOT/.tools/opa/opa"
  )

  if command -v opa >/dev/null 2>&1; then
    candidates+=("$(command -v opa)")
  fi

  for candidate in "${candidates[@]}"; do
    if [[ -n "$candidate" ]] && [[ -x "$candidate" ]] \
       && "$candidate" version 2>&1 | grep -Fq "Version: $OPA_VERSION"; then
      OPA_EXE_PATH=$(CDPATH= cd -- "$(dirname -- "$candidate")" && pwd)/$(basename -- "$candidate")
      OPA_SOURCE=located
      return 0
    fi
  done

  if [[ "$BOOTSTRAP_TOOLS" != 1 ]]; then
    printf 'Pinned OPA %s was not found. Set PURCHASING_OPA_EXE or enable tool bootstrap.\n' "$OPA_VERSION" >&2
    return 1
  fi

  "$REPO_ROOT/scripts/ensure-opa.sh" || return 1
  candidate="$REPO_ROOT/.tools/opa/opa"
  if [[ ! -x "$candidate" ]] || ! "$candidate" version 2>&1 | grep -Fq "Version: $OPA_VERSION"; then
    printf 'OPA bootstrap did not produce pinned version %s.\n' "$OPA_VERSION" >&2
    return 1
  fi
  OPA_EXE_PATH="$candidate"
  OPA_SOURCE=bootstrapped
}

locate_z3() {
  local located candidate
  located=$("$FSTAR_EXE_PATH" --locate_z3 "$Z3_VERSION" 2>/dev/null | tail -n 1)
  for candidate in \
    "$located" \
    "$(dirname -- "$FSTAR_EXE_PATH")/$located" \
    "$(dirname -- "$FSTAR_EXE_PATH")/z3-$Z3_VERSION" \
    "$(dirname -- "$FSTAR_EXE_PATH")/z3"; do
    if [[ -n "$candidate" ]] && [[ -x "$candidate" ]] \
       && "$candidate" --version 2>&1 | grep -Fq "$Z3_VERSION"; then
      Z3_EXE_PATH=$(CDPATH= cd -- "$(dirname -- "$candidate")" && pwd)/$(basename -- "$candidate")
      return 0
    fi
  done

  printf 'F* %s did not expose pinned Z3 %s.\n' "$FSTAR_VERSION" "$Z3_VERSION" >&2
  return 1
}

api_call() {
  local id=$1
  local method=$2
  local path=$3
  local request_body=$4
  local expected_status=$5
  local assertion=$6
  local response_file="$WORK_DIR/api-$id.json"
  local stderr_file="$WORK_DIR/api-$id.stderr"
  local start_ms end_ms duration_ms transport_exit http_status status_ok json_ok assertion_ok passed response_sha
  local curl_args=(-sS --max-time 240 -o "$response_file" -w '%{http_code}' -X "$method" -H 'Content-Type: application/json')

  if [[ -n "$request_body" ]]; then
    curl_args+=(--data "$request_body")
  fi

  start_ms=$(now_ms)
  http_status=$(curl "${curl_args[@]}" "$API_BASE_URL$path" 2>"$stderr_file")
  transport_exit=$?
  end_ms=$(now_ms)
  duration_ms=$((end_ms - start_ms))
  status_ok=false
  json_ok=false
  assertion_ok=false
  passed=false

  [[ "$http_status" == "$expected_status" ]] && status_ok=true
  if [[ ! -s "$response_file" ]] || jq -e . "$response_file" >/dev/null 2>&1; then
    json_ok=true
  fi
  if [[ -z "$assertion" ]]; then
    assertion_ok=true
  elif [[ -s "$response_file" ]] && jq -e "$assertion" "$response_file" >/dev/null 2>&1; then
    assertion_ok=true
  fi
  if [[ $transport_exit -eq 0 && "$status_ok" == true && "$json_ok" == true && "$assertion_ok" == true ]]; then
    passed=true
  fi

  response_sha=$(sha256_file "$response_file")
  jq -cn \
    --arg id "$id" \
    --arg method "$method" \
    --arg url "$API_BASE_URL$path" \
    --arg requestRaw "$request_body" \
    --argjson expectedStatus "$expected_status" \
    --arg httpStatus "$http_status" \
    --argjson transportExitCode "$transport_exit" \
    --arg assertion "$assertion" \
    --argjson assertionPassed "$assertion_ok" \
    --argjson durationMs "$duration_ms" \
    --arg responseSha256 "$response_sha" \
    --argjson passed "$passed" \
    --rawfile responseRaw "$response_file" \
    --rawfile stderr "$stderr_file" \
    'def decode($raw):
       if ($raw | length) == 0 then null
       else try ($raw | fromjson) catch $raw end;
     {id:$id, category:"api", method:$method, url:$url,
      request:decode($requestRaw), expectedStatus:$expectedStatus,
      httpStatus:($httpStatus | tonumber? // $httpStatus),
      transportExitCode:$transportExitCode, assertion:$assertion,
      assertionPassed:$assertionPassed, durationMs:$durationMs,
      responseSha256:$responseSha256, response:decode($responseRaw),
      stderr:$stderr, passed:$passed}' >> "$API_ROWS"

  printf '[api-%s] HTTP %s in %s ms\n' "$id" "$http_status" "$duration_ms"
  if [[ "$passed" != true ]]; then
    FAILURE_COUNT=$((FAILURE_COUNT + 1))
    printf '[api-%s] FAILED; expected HTTP %s and assertion: %s\n' "$id" "$expected_status" "$assertion" >&2
    sed -n '1,120p' "$stderr_file" >&2
    sed -n '1,120p' "$response_file" >&2
    return 1
  fi
  return 0
}

stop_api() {
  local end_ms duration_ms exit_code passed
  if [[ -z "$API_PID" ]]; then
    return
  fi
  if kill -0 "$API_PID" 2>/dev/null; then
    kill "$API_PID" 2>/dev/null || true
  fi
  wait "$API_PID" 2>/dev/null
  exit_code=$?
  end_ms=$(now_ms)
  duration_ms=$((end_ms - API_START_MS))
  passed=true
  record_step \
    api-server \
    api \
    healthy-until-terminated \
    "dotnet run --no-build --project Tmf921.IntentManagement.Api/Tmf921.IntentManagement.Api.fsproj --urls $API_BASE_URL" \
    "$exit_code" \
    "$duration_ms" \
    "$passed" \
    "$API_LOG"
  API_PID=
}

finalize_manifest() {
  local generated_at git_commit git_branch overall_passed api_log_sha fstar_path opa_path z3_path
  generated_at=$(date -u +'%Y-%m-%dT%H:%M:%SZ')
  git_commit=$(git -C "$REPO_ROOT" rev-parse HEAD)
  git_branch=$(git -C "$REPO_ROOT" branch --show-current)
  git -C "$REPO_ROOT" status --short > "$GIT_STATUS_FILE"
  api_log_sha=$(sha256_file "$API_LOG")
  overall_passed=false
  [[ $FAILURE_COUNT -eq 0 ]] && overall_passed=true
  fstar_path=$(relative_path "$FSTAR_EXE_PATH")
  opa_path=$(relative_path "$OPA_EXE_PATH")
  z3_path=$(relative_path "$Z3_EXE_PATH")

  if ! jq -n \
    --arg schemaVersion "1.0" \
    --arg generatedAt "$generated_at" \
    --arg gitCommit "$git_commit" \
    --arg gitBranch "$git_branch" \
    --rawfile gitStatus "$GIT_STATUS_FILE" \
    --arg fstarExpected "$FSTAR_VERSION" \
    --arg fstarPath "$fstar_path" \
    --arg fstarSource "$FSTAR_SOURCE" \
    --arg fstarExecutableSha256 "$(sha256_file "$FSTAR_EXE_PATH")" \
    --arg fstarBootstrapUrl "${FSTAR_BOOTSTRAP_URL:-}" \
    --arg fstarBootstrapSha256 "${FSTAR_BOOTSTRAP_SHA256:-}" \
    --rawfile fstarVersion "$WORK_DIR/step-tool-fstar-version.log" \
    --arg z3Expected "$Z3_VERSION" \
    --arg z3Path "$z3_path" \
    --arg z3ExecutableSha256 "$(sha256_file "$Z3_EXE_PATH")" \
    --rawfile z3Version "$WORK_DIR/step-tool-z3-version.log" \
    --arg opaExpected "$OPA_VERSION" \
    --arg opaPath "$opa_path" \
    --arg opaSource "$OPA_SOURCE" \
    --arg opaExecutableSha256 "$(sha256_file "$OPA_EXE_PATH")" \
    --rawfile opaVersion "$WORK_DIR/step-tool-opa-version.log" \
    --rawfile dotnetVersion "$WORK_DIR/step-tool-dotnet-version.log" \
    --arg jsonSchemaNetVersion "$(sed -n 's/.*JsonSchema.Net\" Version=\"\([^\"]*\)\".*/\1/p' "$API_PROJECT")" \
    --arg apiBaseUrl "$API_BASE_URL" \
    --arg apiServerLogSha256 "$api_log_sha" \
    --rawfile apiServerLog "$API_LOG" \
    --argjson failureCount "$FAILURE_COUNT" \
    --argjson overallPassed "$overall_passed" \
    --slurpfile commands "$STEP_ROWS" \
    --slurpfile apiSteps "$API_ROWS" \
    --slurpfile sourceFiles "$SOURCE_ROWS" \
    --slurpfile q1 "$WORK_DIR/api-q1.json" \
    --slurpfile q2 "$WORK_DIR/api-q2.json" \
    --slurpfile regulated "$WORK_DIR/api-regulated.json" \
    --slurpfile confirm "$WORK_DIR/api-confirm.json" \
    '
    def timings($values):
      ($values | map(select(type == "number")) | sort) as $s
      | ($s | length) as $n
      | if $n == 0 then null
        else {
          samples: $n,
          minMs: $s[0],
          medianMs:
            (if ($n % 2) == 1
             then $s[($n / 2 | floor)]
             else (($s[($n / 2 - 1)] + $s[($n / 2)]) / 2)
             end),
          p95Ms: $s[(($n * 0.95 | ceil) - 1)],
          maxMs: $s[-1]
        }
        end;
    {
      schemaVersion: $schemaVersion,
      generatedAt: $generatedAt,
      generatedBy: "scripts/run-purchasing-evaluation.sh",
      repository: {
        commit: $gitCommit,
        branch: $gitBranch,
        workingTreeStatus: ($gitStatus | split("\n") | map(select(length > 0))),
        sourceFiles: $sourceFiles
      },
      toolchain: {
        dotnet: {versionOutput: ($dotnetVersion | rtrimstr("\n"))},
        jsonSchema: {
          specification: "Draft 2020-12",
          evaluator: "JsonSchema.Net",
          packageVersion: $jsonSchemaNetVersion
        },
        fstar: {
          expectedVersion: $fstarExpected,
          executable: $fstarPath,
          source: $fstarSource,
          versionOutput: ($fstarVersion | rtrimstr("\n")),
          executableSha256: $fstarExecutableSha256,
          bootstrapUrl: (if ($fstarBootstrapUrl | length) == 0 then null else $fstarBootstrapUrl end),
          bootstrapArchiveSha256: (if ($fstarBootstrapSha256 | length) == 0 then null else $fstarBootstrapSha256 end)
        },
        z3: {
          expectedVersion: $z3Expected,
          executable: $z3Path,
          versionOutput: ($z3Version | rtrimstr("\n")),
          executableSha256: $z3ExecutableSha256
        },
        opa: {
          expectedVersion: $opaExpected,
          executable: $opaPath,
          source: $opaSource,
          versionOutput: ($opaVersion | rtrimstr("\n")),
          executableSha256: $opaExecutableSha256
        }
      },
      commands: $commands,
      apiTranscript: {
        baseUrl: $apiBaseUrl,
        steps: $apiSteps,
        exactScenario: {
          q1: {
            revision: $q1[0].revision,
            allocation: [$q1[0].allocation.zoneA, $q1[0].allocation.zoneB, $q1[0].allocation.zoneC],
            computeTermCostCents: $q1[0].quote.computeTermCostCents,
            storageTermCostCents: $q1[0].quote.storageTermCostCents,
            discountCents: $q1[0].quote.discountCents,
            totalCents: $q1[0].quote.totalCents
          },
          q2: {
            revision: $q2[0].revision,
            allocation: [$q2[0].allocation.zoneA, $q2[0].allocation.zoneB, $q2[0].allocation.zoneC],
            computeTermCostCents: $q2[0].quote.computeTermCostCents,
            storageTermCostCents: $q2[0].quote.storageTermCostCents,
            discountCents: $q2[0].quote.discountCents,
            totalCents: $q2[0].quote.totalCents
          },
          regulated: {
            revision: $regulated[0].revision,
            allocationId: $regulated[0].allocation.id,
            quoteId: $regulated[0].quote.id,
            workload: $regulated[0].currentRequest.workload,
            profile: $regulated[0].currentRequest.profile,
            residencyActive: (([$regulated[0].evidence[]? | select(.kind == "residency" and .status == "active")] | length) > 0)
          },
          confirmation: {
            stage: $confirm[0].stage,
            orderId: $confirm[0].issuedOrder.id,
            totalCents: $confirm[0].issuedOrder.totalCents,
            certificateDigest: $confirm[0].issuedOrder.certificateDigest,
            attestationIds: $confirm[0].issuedOrder.attestationIds
          }
        },
        serverLogSha256: $apiServerLogSha256,
        serverLog: $apiServerLog
      },
      timingSummaries: {
        scopeNote:
          "Descriptive summaries over heterogeneous recorded actions in this single run; they are not per-component allocator, OPA, checker, or end-to-end benchmark distributions.",
        allRecordedCommands: timings([$commands[].durationMs]),
        dotnetTestCommands: timings([$commands[] | select(.category == "dotnet-test") | .durationMs]),
        fstarVerificationCommands: timings([$commands[] | select(.category == "fstar") | .durationMs]),
        opaPolicyTestCommands: timings([$commands[] | select(.category == "opa") | .durationMs]),
        guidedApiActions: timings([$apiSteps[].durationMs])
      },
      outcome: {
        passed: $overallPassed,
        failureCount: $failureCount
      }
    }' > "$MANIFEST_PATH.tmp"; then
    FAILURE_COUNT=$((FAILURE_COUNT + 1))
    rm -f "$MANIFEST_PATH.tmp"
    printf 'Failed to assemble the purchasing evaluation manifest.\n' >&2
    return 1
  fi

  mv "$MANIFEST_PATH.tmp" "$MANIFEST_PATH"
  printf 'Frozen manifest: %s\n' "$MANIFEST_PATH"
  printf 'Manifest SHA-256: %s\n' "$(sha256_file "$MANIFEST_PATH")"
}

cd "$REPO_ROOT"
for command_name in dotnet jq curl git perl tar; do
  require_command "$command_name"
done

FSTAR_BOOTSTRAP_URL=
FSTAR_BOOTSTRAP_SHA256=
FSTAR_SOURCE=
OPA_SOURCE=
locate_fstar || exit 2
locate_z3 || exit 2
locate_opa || exit 2

TOOL_ENV=(
  env
  "TMF921_FSTAR_EXE=$FSTAR_EXE_PATH"
  "FSTAR_EXE=$FSTAR_EXE_PATH"
  "TMF921_Z3_EXE=$Z3_EXE_PATH"
  "Z3_EXE=$Z3_EXE_PATH"
  "OPA_EXE=$OPA_EXE_PATH"
  "PURCHASING_OPA_EXE=$OPA_EXE_PATH"
  "OPENAI_API_KEY="
  "IntentLlm__UseScenarioFixtures=true"
)

run_step tool-dotnet-version tool success "dotnet --version" dotnet --version || true
run_step tool-fstar-version tool success "$(relative_path "$FSTAR_EXE_PATH") --version" "$FSTAR_EXE_PATH" --version || true
run_step tool-z3-version tool success "$(relative_path "$Z3_EXE_PATH") --version" "$Z3_EXE_PATH" --version || true
run_step tool-opa-version tool success "$(relative_path "$OPA_EXE_PATH") version" "$OPA_EXE_PATH" version || true

SOURCE_FILES=(
  "$REPO_ROOT/Dockerfile"
  "$REPO_ROOT/compose.yaml"
  "$REPO_ROOT/README.md"
  "$REPO_ROOT/TMForumDemo.fst.config.json"
  "$API_PROJECT"
  "$TEST_PROJECT"
  "$REPO_ROOT/Tmf921.IntentManagement.Api/Program.fs"
  "$FSTAR_MODEL"
  "$FSTAR_SUCCESS"
  "$REPO_ROOT/Tmf921.IntentManagement.Api/FStar/ProviderIntentAdmission.fst"
  "$REPO_ROOT/Tmf921.IntentManagement.Api/PurchasingDomain.fs"
  "$REPO_ROOT/Tmf921.IntentManagement.Api/PurchasingOpa.fs"
  "$REPO_ROOT/Tmf921.IntentManagement.Api/PurchasingProofChecker.fs"
  "$REPO_ROOT/Tmf921.IntentManagement.Api/PurchasingEvents.fs"
  "$REPO_ROOT/Tmf921.IntentManagement.Api/PurchasingSessions.fs"
  "$REPO_ROOT/Tmf921.IntentManagement.Api/Controllers/PurchasingController.fs"
  "$REPO_ROOT/Tmf921.IntentManagement.Api.Tests/PurchasingTests.fs"
  "$POLICY_DIR/purchasing.rego"
  "$POLICY_DIR/purchasing_test.rego"
  "$REPO_ROOT/Tmf921.IntentManagement.Api/PurchasingSchemas/PurchaseSnapshot.schema.json"
  "$REPO_ROOT/scripts/ensure-opa.sh"
  "$REPO_ROOT/scripts/run-purchasing-evaluation.sh"
  "$REPO_ROOT/docs/icnp2026_submission/evaluation/README.md"
  "$REPO_ROOT/docs/icnp2026_submission/icnp2026_submission.tex"
  "$REPO_ROOT/Tmf921.IntentManagement.Api/wwwroot/index.html"
  "$REPO_ROOT/Tmf921.IntentManagement.Api/wwwroot/purchase/index.html"
  "$REPO_ROOT/Tmf921.IntentManagement.Api/wwwroot/purchase/app.js"
  "$REPO_ROOT/Tmf921.IntentManagement.Api/wwwroot/purchase/styles.css"
)
while IFS= read -r fixture; do
  SOURCE_FILES+=("$fixture")
done < <(find "$FSTAR_PURCHASING_DEMO_DIR/expected-failures" "$FSTAR_DEMO_DIR/expected-failures" -type f -name '*.fst' -print | LC_ALL=C sort)

for source_file in "${SOURCE_FILES[@]}"; do
  if [[ -f "$source_file" ]]; then
    jq -cn \
      --arg path "$(relative_path "$source_file")" \
      --arg sha256 "$(sha256_file "$source_file")" \
      '{path:$path, sha256:$sha256}' >> "$SOURCE_ROWS"
  fi
done

run_step \
  dotnet-purchasing-tests \
  dotnet-test \
  success \
  "dotnet test Tmf921.IntentManagement.Api.Tests/Tmf921.IntentManagement.Api.Tests.fsproj --configuration Release --filter FullyQualifiedName~Purchasing" \
  "${TOOL_ENV[@]}" dotnet test "$TEST_PROJECT" --configuration Release --nologo --verbosity minimal --filter 'FullyQualifiedName~Purchasing' || true

run_step \
  dotnet-full-tests \
  dotnet-test \
  success \
  "dotnet test Tmf921.IntentManagement.Api.Tests/Tmf921.IntentManagement.Api.Tests.fsproj --configuration Release" \
  "${TOOL_ENV[@]}" dotnet test "$TEST_PROJECT" --configuration Release --nologo --verbosity minimal || true

run_step \
  opa-policy-tests \
  opa \
  success \
  ".tools/opa/opa test Tmf921.IntentManagement.Api/PurchasingPolicies --verbose --parallel 1 --timeout 30s" \
  "$OPA_EXE_PATH" test "$POLICY_DIR" --verbose --parallel 1 --timeout 30s || true

run_step \
  fstar-purchasing-core \
  fstar \
  success \
  "fstar.exe --smt <pinned-z3> --include Tmf921.IntentManagement.Api/FStar/Purchasing Tmf921.IntentManagement.Api/FStar/Purchasing/VerifiedCloudPurchasing.fst" \
  "$FSTAR_EXE_PATH" --smt "$Z3_EXE_PATH" --include "$FSTAR_PURCHASING_DIR" "$FSTAR_MODEL" || true

run_step \
  fstar-purchasing-success \
  fstar \
  success \
  "fstar.exe --smt <pinned-z3> --include <purchasing-model> --include <purchasing-demo> VerifiedCloudPurchasing.Success.fst" \
  "$FSTAR_EXE_PATH" --smt "$Z3_EXE_PATH" --include "$FSTAR_PURCHASING_DIR" --include "$FSTAR_PURCHASING_DEMO_DIR" "$FSTAR_SUCCESS" || true

for fixture in "$FSTAR_PURCHASING_DEMO_DIR/expected-failures"/*.fst; do
  fixture_name=$(basename -- "$fixture" .fst)
  fixture_id=$(printf '%s' "$fixture_name" | tr '[:upper:]' '[:lower:]' | tr -c 'a-z0-9' '-')
  run_step \
    "fstar-expected-failure-$fixture_id" \
    fstar \
    verification-failure \
    "fstar.exe <purchasing includes> $(relative_path "$fixture") (must fail verification)" \
    "$FSTAR_EXE_PATH" --smt "$Z3_EXE_PATH" --include "$FSTAR_PURCHASING_DIR" --include "$FSTAR_PURCHASING_DEMO_DIR" "$fixture" || true
done

for fixture in "$FSTAR_DEMO_DIR/expected-failures"/*.fst; do
  fixture_name=$(basename -- "$fixture" .fst)
  fixture_id=$(printf '%s' "$fixture_name" | tr '[:upper:]' '[:lower:]' | tr -c 'a-z0-9' '-')
  run_step \
    "fstar-transfer-expected-failure-$fixture_id" \
    fstar \
    verification-failure \
    "fstar.exe <TMF921 includes> $(relative_path "$fixture") (must fail verification)" \
    "$FSTAR_EXE_PATH" --smt "$Z3_EXE_PATH" --include "$FSTAR_BASE_DIR" --include "$FSTAR_DEMO_DIR" "$fixture" || true
done

API_START_MS=$(now_ms)
"${TOOL_ENV[@]}" \
  "ASPNETCORE_URLS=$API_BASE_URL" \
  "DOTNET_ENVIRONMENT=Production" \
  dotnet run --no-build --configuration Release --project "$API_PROJECT" --no-launch-profile \
  > "$API_LOG" 2>&1 &
API_PID=$!

api_ready=false
for ((attempt = 1; attempt <= 180; attempt++)); do
  if curl -fsS --max-time 2 "$API_BASE_URL/health" >/dev/null 2>&1; then
    api_ready=true
    break
  fi
  if ! kill -0 "$API_PID" 2>/dev/null; then
    break
  fi
  sleep 0.5
done

if [[ "$api_ready" == true ]]; then
  api_call health GET /health '' 200 '.status == "ok"' || true
  api_call create POST /api/purchasing/v1/sessions '{"mode":"guided"}' 201 '.revision == 0 and .stage == "awaiting-request"' || true
  SESSION_ID=$(jq -r '.id // empty' "$WORK_DIR/api-create.json")

  if [[ -n "$SESSION_ID" ]]; then
    api_call \
      q1 \
      POST \
      "/api/purchasing/v1/sessions/$SESSION_ID/messages" \
      '{"text":"Request 80 H100 GPUs in us-east-1 for 12 months for a confidential workload."}' \
      200 \
      '.revision == 1
       and .allocation.zoneA == 16 and .allocation.zoneB == 34 and .allocation.zoneC == 30
       and .quote.computeTermCostCents == 86064000
       and .quote.storageTermCostCents == 960000
       and .quote.discountCents == 8606400
       and .quote.totalCents == 78417600
       and .ready == true
       and .comparisons.jsonSchema.accepted == true
       and .comparisons.procedural.accepted == true
       and .comparisons.opa.accepted == true
       and .comparisons.dependentTypes.accepted == true' || true

    api_call \
      q2 \
      POST \
      "/api/purchasing/v1/sessions/$SESSION_ID/messages" \
      '{"text":"Change the quantity to 100 GPUs."}' \
      200 \
      '.revision == 2
       and .allocation.zoneA == 20 and .allocation.zoneB == 50 and .allocation.zoneC == 30
       and .quote.computeTermCostCents == 107760000
       and .quote.storageTermCostCents == 1200000
       and .quote.discountCents == 10776000
       and .quote.totalCents == 98184000
       and ([.evidence[] | select(.kind == "security" and .status == "reused")] | length) > 0
       and ([.evidence[] | select(.kind == "allocation" and .status == "invalidated")] | length) > 0
       and ([.evidence[] | select(.kind == "budget" and .status == "invalidated")] | length) > 0
       and ([.evidence[] | select(.kind == "approval" and .status == "invalidated")] | length) > 0
       and .ready == true' || true

    Q2_ALLOCATION_ID=$(jq -r '.allocation.id // empty' "$WORK_DIR/api-q2.json")
    Q2_QUOTE_ID=$(jq -r '.quote.id // empty' "$WORK_DIR/api-q2.json")
    api_call \
      regulated \
      POST \
      "/api/purchasing/v1/sessions/$SESSION_ID/messages" \
      '{"text":"This is regulated US healthcare data."}' \
      200 \
      ".revision == 3
       and .allocation.id == \"$Q2_ALLOCATION_ID\"
       and .quote.id == \"$Q2_QUOTE_ID\"
       and .currentRequest.workload == \"regulated-us-healthcare\"
       and .currentRequest.profile == \"regulated\"
       and ([.evidence[] | select(.kind == \"allocation\" and .status == \"reused\")] | length) > 0
       and ([.evidence[] | select(.kind == \"budget\" and .status == \"reused\")] | length) > 0
       and ([.evidence[] | select(.kind == \"approval\" and .status == \"reused\")] | length) > 0
       and ([.evidence[] | select(.kind == \"security\" and .status == \"invalidated\")] | length) > 0
       and ([.evidence[] | select(.kind == \"residency\" and .status == \"active\")] | length) > 0
       and .ready == true" || true

    api_call \
      confirm \
      POST \
      "/api/purchasing/v1/sessions/$SESSION_ID/messages" \
      '{"text":"Confirm purchase."}' \
      200 \
      '.stage == "issued"
       and .issuedOrder.totalCents == 98184000
       and (.issuedOrder.attestationIds | length) == 4
       and ([.evidence[] | select(.kind == "budget" and .status == "consumed")] | length) > 0' || true

    api_call delete DELETE "/api/purchasing/v1/sessions/$SESSION_ID" '' 204 '' || true
  else
    FAILURE_COUNT=$((FAILURE_COUNT + 1))
    printf 'API create response did not contain a session id.\n' >&2
  fi
else
  FAILURE_COUNT=$((FAILURE_COUNT + 1))
  printf 'API did not become healthy at %s.\n' "$API_BASE_URL" >&2
  sed -n '1,200p' "$API_LOG" >&2
fi

stop_api
finalize_manifest

if [[ $FAILURE_COUNT -ne 0 ]]; then
  printf 'Purchasing evaluation completed with %s failure(s).\n' "$FAILURE_COUNT" >&2
  exit 1
fi

printf 'Purchasing evaluation passed.\n'
