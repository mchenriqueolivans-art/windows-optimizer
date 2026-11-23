# NEXT Action-Level Migration Audit Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans. Follow the test-first steps below.

**Goal:** Make the migration catalog account for every allowed `advanced` and `performance` action in the local NEXT source, with explicit provenance and disposition.

**Architecture:** Keep the existing RESET executor and UI. Expand the metadata catalog into action-level entries, distinguish RESET-native reused controls from NEXT actions, and add a test against a pinned inventory of source action IDs.

**Tech Stack:** C# 12, .NET 8, WPF, existing console test harness.

**Spec:** `docs/superpowers/specs/2026-10-30-next-engine-migration-design.md`

## Global Constraints

- Do not edit `NEXT-Optimizer` or `ResetExplode`.
- Do not mutate Windows settings while reviewing or testing.
- Never classify an action as migrated unless its exact source ID exists in NEXT or its RESET origin is explicit.
- Actions without demonstrated benefit and reversible implementation remain unimplemented and get an explicit disposition.

## Review Focus

- Every allowed NEXT `advanced` action ID has one catalog disposition.
- Every controlled NEXT `performance` action ID has one catalog disposition.
- RESET-native controls are not attributed to nonexistent NEXT source IDs.
- No new action enters the default workflow as a result of this metadata audit.

---

### Task 1: Exact source-action coverage

**Files:**
- Modify: `NexOptimizationCatalog.cs`
- Modify: `NexPerformance.Tests/Program.cs`
- Modify: `docs/next-engine-migration-status.md`
- Test: `NexPerformance.Tests/Program.cs`

**Interfaces:**
- Consumes: `NexOptimizationCatalog.Actions` and the current NEXT allowlists in `NEXT-Optimizer/src-tauri/src/advanced.rs` and `performance.rs`.
- Produces: action-level `SourceId` records with a disposition for each reviewed source action.

- [x] **Step 1: Add the failing source-coverage assertions**
  Pin the exact allowed action IDs from NEXT in the test harness. Assert every expected `advanced::<id>` and `performance::<id>` has exactly one catalog record and assert RESET-native `hags`, `windowed`, and `mouse` are not attributed to NEXT.

- [x] **Step 2: Run the suite and verify the expected failure**
  Run: `dotnet run --project NexPerformance.Tests/NexPerformance.Tests.csproj`
  Expected: the new source-coverage assertions fail for unlisted actions and false NEXT provenance.

- [x] **Step 3: Expand the catalog minimally**
  Replace aggregate `advanced`/`performance` entries with exact action IDs and dispositions. Add a `NotMigrated` disposition for reviewed actions that are not appropriate for the current product, and a `ReusedFromReset` disposition for RESET-native controls.

- [x] **Step 4: Update the migration report**
  Document which action classes are integrated, reused, read-only, deferred, or excluded, and state that this audit does not apply any Windows changes.

- [x] **Step 5: Verify the full suite and formatting**
  Run: `dotnet run --project NexPerformance.Tests/NexPerformance.Tests.csproj`
  Expected: all checks pass, including exact source-action coverage and the unchanged six-action default batch.
  Run: `git diff --check`
  Expected: no whitespace errors.
  Run: `dotnet build ResetExplode.csproj -p:ApplicationManifest=app.test.manifest -p:OutputPath=bin/FinalReview/`
  Expected: successful WPF build, zero errors, and the pre-existing warning count only.

- [x] **Step 6: Preserve the existing uncommitted branch state**
  Do not commit or stage unrelated existing work; report the changed files and leave branch integration to the user.
