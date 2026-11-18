# BrewTrack - Brewfather Spike Plan

Version: 0.1 (draft for review)
Date: 2026-11-12
Purpose: settle the open Brewfather questions (F1, F2 in `BrewTrack - High Level Architecture.md`) with real data from your account before the Brewfather slice (roadmap step 3) and the Ingredient dashboard (step 5) are built.
Inputs: `BrewTrack - Question Log.md` (I1, I2, I7, I8, D1–D8, B9, C6, X3), `BrewTrack - Data Model.md` (section 8), and the public Brewfather API documentation.

---

## 1. Why a spike, and what it must produce

The design depends on several things the documentation does not settle: which amount means "actual used", whether anything signals that a batch changed, and how real names look across your batches. A short, throwaway investigation against your own data is cheaper than finding out after the tables are built.

**Outputs:**

1. A findings document (`BrewTrack - Brewfather Spike Findings.md`) answering the questions in section 4.
2. A set of **sanitised sample responses** to use as fixtures for the adapter's contract tests.
3. A **call budget** for the sync, checked against the documented rate limit.
4. Concrete updates to the data model for step 3 (cache tables and normalisation rules).

**Timebox:** one or two sittings. The spike is read-only, writes nothing to Brewfather, and produces no application code worth keeping beyond the fixtures and the notes.

---

## 2. What the documentation already says

Read from `docs.brewfather.app` on 2026-11-12. The batch-event section and the enums page were only partly read, so anything about them is marked as not verified.

| Topic | Documented fact | Consequence for BrewTrack |
|-------|-----------------|---------------------------|
| Base URL and version | `https://api.brewfather.app/v2`. API v1 is deprecated and will be discontinued. | Build against v2 only. |
| Authentication | `authorization` header holding the Base64 of `userid:apikey` (Basic auth). Keys are created in the app under Settings → API keys. | Matches the design: credentials supplied by environment, used server-side only. |
| Scopes | Separate read, write and delete scopes for `recipes`, `batches` and `inventory` (for example `batches.read`). Missing scope returns 403, bad credentials 401. | Create the key with **read scopes only**. Read-only toward Brewfather is then enforced by Brewfather, not only by our code (I1, I2). |
| Plan required | **Not stated** in the pages read. | Confirm in the spike that you can create a key on your plan. |
| Rate limit | **500 calls per hour per active API key.** It can change without notice. HTTP 429 carries a `Retry-After` header. Using several keys to get around the limit is prohibited by the API terms. | Use one key. Design for 429 with back-off. Keep the limit configurable. |
| Page size | Lists take `limit` (default 10, **maximum 50**) and `start_after` (the `_id` of the last item). Also `order_by` and `order_by_direction`. | Paging is cursor-based and the page size is small, so call count matters. |
| Field selection | List calls return a small default field set. `include` adds named fields. `complete=true` returns everything. Single-item calls return everything when `include` is omitted. | One list call with `complete=true` may return full batches 50 at a time. To be confirmed. |
| Batch list filter | `status` filter accepts Planning, Brewing, Fermenting, Conditioning, Completed, Archived. With no filter, all statuses come back. | These are the status values for D1. |
| Endpoints (read) | `GET /batches`, `/batches/:id`, `/batches/:id/readings`, `/batches/:id/readings/last`, `/batches/:id/brewtracker`, `/recipes`, `/recipes/:id`, and `/inventory/{fermentables,hops,miscs,yeasts}` with item variants. | Everything in I2 is available except as noted below. |
| Not available | No endpoint for reviews, devices, or batch creation. No readings write. Batch notes and taste logs exist only as fields on the batch. | "Review notes" (I2) come from batch fields (`notes`, `batchNotes`, `tasteLogs`, `tasteRating`, `tasteNotes`). |
| Style | The batch has **no top-level style field**. Style is `recipe.style` (embedded recipe). | D8: read style from the embedded recipe. Needs checking against your data. |
| Ingredients | The batch carries `batchFermentables`, `batchHops`, `batchMiscs`, `batchYeasts`, each element with the ingredient fields plus `removedFromInventory`, `removedAmount`, `removedUnit`, `inventoryUnit`, `checked`, `notInRecipe`. There are also `*Local` variants for items not matched to your inventory. The embedded `recipe` also has its own ingredient arrays. | Candidates for "actual used" (D3). Which field reflects reality is question Q1. |
| Dates | `brewDate`, `fermentationStartDate`, `bottlingDate` are Unix milliseconds. | D2 uses brew date. Time zone handling matters near midnight and New Year (Q9). |
| Units | Data is returned in metric. | Matches the design (store metric). |
| Readings | Not part of the batch. Separate calls: all readings or the last one. Fields include `time`, `sg`, `temp`, `type`, `pressure`, `ph`, `battery`. | Readings cost one call per batch, so fetch them only for active batches. |
| Writes | Batch PATCH supports only `status` and measured values. | Not used, because BrewTrack is read-only toward Brewfather. |
| Change detection | **No** modified-since parameter, ETag or change feed is documented. | See section 3. This contradicts an assumption in the architecture. |
| Caching or polling guidance | Not stated. | Our own design (3-hourly polling) stands. |

---

## 3. Corrections to the architecture

These come from the documentation and will be applied to the High Level Architecture now. The spike confirms or refines them.

1. **No documented incremental sync.** The architecture says incremental fetch "where the API allows it". The documented API has cursor paging but no way to ask for what changed. The default is therefore a **full re-read each cycle**, which is cheap at your likely data volume (see the call budget in section 6). If the spike finds a modification timestamp or version field, it can be used to skip work.
2. **The rate limit is known.** 500 calls per hour per key, with `Retry-After` on 429. It is no longer something to "check".
3. **Key scopes.** The key will have read scopes only.
4. **Style location.** Style comes from `recipe.style` embedded in the batch.
5. **Reviews and notes.** There is no review endpoint. These are batch fields.
6. **Readings are per-batch calls**, not part of the batch payload.

---

## 4. Questions the spike must answer

Priority: **H** blocks a design decision, **M** affects a rule or table, **L** is a nice-to-know.

| # | Question | Pri | Drives | How to find out |
|---|----------|-----|--------|-----------------|
| Q1 | **Which field is the "actual used" amount** for each ingredient on a batch: the amount on `batchFermentables` and its siblings, `removedAmount`, or the embedded recipe's amount? Do they differ when you substituted or changed a quantity during a brew? | H | D3, `IngredientUsage` | Pick 3 to 5 batches where you know you deviated from the recipe. Compare the three sources side by side for each ingredient. |
| Q2 | Is there **any signal that a batch changed** (modified timestamp, version, ETag) so unchanged batches can be skipped? | M | Sync strategy | Inspect a full batch for timestamp or version fields. Send a request with `If-None-Match` or `If-Modified-Since` and see whether the server honours it. Edit a batch note in the app, re-fetch, and compare what changed. |
| Q3 | Does a list call with **`complete=true`** return the full batch, including ingredient arrays, `recipe.style` and notes? Or must each batch be fetched individually? | H | Call budget | Fetch one page of 50 with `complete=true` and compare it against single-batch calls. |
| Q4 | What are the **exact status values** on real batches, and how do "Archived" and "hidden" batches behave? Do hidden batches appear in the list? | H | D1, filtering | Count batches per status. Check the `hidden` flag. |
| Q5 | What does the **style object** contain (name, category, guide), and how often is it empty or free text? | M | D8 | Dump `recipe.style` for every batch and tabulate. |
| Q6 | How **messy are ingredient names** across your batches (for example "Citra", "Citra (US)", with suppliers or crop years)? | M | D4 grouping rules | Collect every distinct hop, fermentable, yeast and misc name with counts. This seeds the first grouping table. |
| Q7 | What do **inventory items** look like, and which are returned (the docs say only items you added, edited or have stock for)? | L | Step 3 cache shape | Dump each inventory type and compare counts with the app. |
| Q8 | What do **readings** look like for a fermenting batch (types, frequency, volume), and what does the last-reading call return? | M | Dashboard "fermentation summary" widget | Fetch readings for two or three batches in Fermenting or Conditioning. |
| Q9 | Are **`brewDate` values stored at midnight UTC or at a local time**? Does the year come out right for batches brewed near New Year? | M | D2, year assignment | Compare raw values with the dates shown in the Brewfather app for several batches, including late December and early January ones. |
| Q10 | Are **`_id` values for batches and recipes stable**? Does the recipe embedded in a batch carry its original recipe id, and does a recipe edit or new version change it? | H | B9 tagging, V15 | Check the embedded `recipe` for an id and version fields. Compare with `GET /recipes/:id` for the same recipe. |
| Q11 | What **response headers** come back (rate-limit counters, ETag, caching)? | M | Rate limiter | Record headers from a handful of calls. |
| Q12 | Can the **read-only key** actually be created on your plan, and does it behave as expected (403 on anything beyond read)? | H | Setup | Create the key. Optionally confirm that an empty-body write request is rejected with 403 (see step S1). |
| Q13 | What are the **sizes** of the payloads (one full batch, a page of 50, all batches)? | L | Storage and sync time | Measure while doing S2. |
| Q14 | Do **notes, taste logs and measurements** have a stable shape worth caching, or should they be kept as raw JSON only? | L | I2, review notes | Inspect a few batches with real notes. |

---

## 5. Method

### 5.1 Setup (no code beyond scripts)

1. In Brewfather, create an API key under **Settings → API keys** with only `batches.read`, `recipes.read` and `inventory.read`. Name it "BrewTrack spike" so it can be revoked afterwards.
2. Put the credentials in environment variables on your machine: `BREWFATHER_USER_ID` and `BREWFATHER_API_KEY`. **Do not paste the key into chats, documents or source control.**
3. Use throwaway scripts (curl plus jq, or a short .NET or Python script) that read those variables and write responses to a local `spike-data/` folder. Add the folder to `.gitignore` before saving anything.
4. Every script counts its own calls so the spike stays far below 500 per hour, and sleeps between calls.

I can write the scripts. You run them locally, so the key never leaves your machine.

### 5.2 Steps

Call counts assume roughly 150 batches, 100 recipes and a few dozen inventory items. Adjust after S2.

| Step | What | Answers | Calls (approx.) |
|------|------|---------|-----------------|
| S1 | **Authenticate.** `GET /batches?limit=1`. Record status, headers and the body shape. Optionally send an empty-body `PATCH` to one batch with the read-only key and expect 403 (it carries no valid fields, so nothing can change even if it were accepted). | Q11, Q12 | 2 |
| S2 | **Dump all batches** with `complete=true`, 50 per page, following `start_after`. Save each page. Record page count, total, timings and sizes. | Q3, Q4, Q13 | 3–4 |
| S3 | **Compare ingredient sources** for 3 to 5 chosen batches: batch arrays, `removedAmount`, embedded recipe, and the live `GET /recipes/:id`. Tabulate differences. | Q1, Q10 | 5–10 |
| S4 | **Tabulate** (from the S2 data, no new calls): statuses and hidden flags, styles, distinct ingredient names with counts, the date fields for time-zone checks. | Q4, Q5, Q6, Q9, Q14 | 0 |
| S5 | **Change detection.** Look for timestamp or version fields. Try conditional-request headers. Edit a note on one batch in the app, re-fetch it, and diff against the earlier copy. | Q2 | 4–6 |
| S6 | **Dump recipes and the four inventory types** with `complete=true`. | Q7, Q10 | 6–10 |
| S7 | **Readings.** For two or three fermenting or conditioning batches, fetch `/readings` and `/readings/last`. | Q8 | 6 |
| S8 | **Write up** the findings and **sanitise** the samples (section 7). | All | 0 |

Total: about **30 to 45 calls**, well inside one hour's allowance.

**Not done on purpose:** no attempt to trigger a 429. The documented behaviour (limit and `Retry-After`) is simulated in the adapter's tests instead, so the spike does not risk the key.

---

## 6. Sync call budget

With the page size fixed at 50, the cost of one full sync is:

```
calls = ceil(batches / 50)            ← batch pages (complete=true, if Q3 allows)
      + ceil(recipes / 50)            ← recipe pages
      + 4 × ceil(items / 50)          ← inventory types (usually 1 page each)
      + activeBatches                 ← readings, only Fermenting / Conditioning
```

Worked example for 150 batches, 100 recipes, 3 active batches: 3 + 2 + 4 + 3 = **12 calls per sync**.

| Scenario | Calls per sync | Syncs per hour | Calls per hour | Share of the 500 limit |
|----------|----------------|----------------|----------------|------------------------|
| Default (every 3 hours) | 12 | 0.33 | 4 | under 1% |
| Manual refresh pressed 5 times in an hour | 12 | 5 | 60 | 12% |
| Worst case, if Q3 fails and every batch needs its own call | about 160 | 1 | 160 | 32% |

So the budget holds even in the pessimistic case. The adapter still enforces a ceiling: it counts calls per rolling hour, refuses to start a sync that would exceed a configurable share of the limit, and honours `Retry-After`.

If Q2 finds a change signal, the sync can skip unchanged batches. That is an optimisation, not a requirement.

---

## 7. Findings and fixtures

**Findings document** (`BrewTrack - Brewfather Spike Findings.md`): one section per question, with the evidence (field names and a short quoted value, not whole payloads), the answer, and the design decision it leads to.

**Fixtures** for contract tests (`tests/fixtures/brewfather/` in the repository):

- Keep a small, representative set: a few batches in different statuses, one with substitutions, one with notes, one with readings, a recipe, and an inventory page.
- **Sanitise before committing.** Remove or replace brewer names, free-text notes, tasting comments, image URLs, user ids and anything else personal. Keep the structure, field names and number formats.
- Never commit the full dump or the `spike-data/` folder.

---

## 8. Decision gates

How the answers change the design:

| Question | Outcome | Design response |
|----------|---------|-----------------|
| Q1 | A batch-level amount reflects what was actually used | Use it for `IngredientUsage`. Keep the recipe amount in the raw snapshot only. |
| Q1 | Only `removedAmount` reflects reality (batches where inventory was deducted) | Use it where `removedFromInventory` is true, otherwise fall back to the batch amount. Mark the source on each usage row. |
| Q1 | Neither is reliable | Use the recipe amount, show a "planned amounts" label on the report, and rely on overrides (D10). Revisit D3 with you. |
| Q2 | A change signal exists | Store it and skip unchanged batches. |
| Q2 | No signal | Keep the full re-read. Compare normalised content hashes locally only to decide whether to write rows and fire events. |
| Q3 | `complete=true` list calls return full batches | Use paged list calls (the cheap path). |
| Q3 | They do not | Fetch each batch individually, only for batches whose default-list fields changed or that are new, and accept the larger budget (still inside the limit). |
| Q4 | Archived batches exist in volume | Decide whether D1 ("all from Brewing onwards") includes Archived. Assumed yes, since archived batches are finished brews. Needs your confirmation after seeing the data. |
| Q9 | `brewDate` is not reliable around midnight | Convert using the configured display time zone and record the rule. |
| Q10 | Recipe ids are not stable across edits | Tag by batch for the planning link and treat the recipe tag as a convenience (V15 still holds: one batch, one recipe). |

---

## 9. Guardrails

- **Least privilege.** Read scopes only. Revoke the spike key afterwards and create a fresh read-only key for the application.
- **Terms of service.** One key, no rotating keys to raise the limit, and a polling rate that respects the documented allowance.
- **Privacy.** Your batch notes and tasting comments are personal. They stay on your machine and out of documents, commits and chat.
- **Stability.** The docs say the rate limits and API can change without notice. The adapter treats unknown fields as ignorable, keeps the raw snapshot, and surfaces provider errors in the health banner.
- **Read-only.** The spike and the application never send a write request to Brewfather.

---

## 10. Impact on the other documents

After the spike, these get updated:

| Document | Change |
|----------|--------|
| Data Model, section 8 | Replace the indicative step 3 tables with full definitions: `bf_batch`, `bf_recipe`, raw snapshot storage, provider health, `override`, and the normalised ingredient lines. |
| High Level Architecture, sections 6.4 and 6.6 | Record the real sync strategy, call budget and the "actual used" rule. |
| Question Log | Close D3 (and D1 if Archived needs a decision). |
| Delivery roadmap | Adjust step 3 and step 5 estimates if the findings change the scope. |

---

## 11. Exit criteria

The spike is done when:

1. Q1, Q2, Q3, Q4 and Q10 (the **H** and decision-blocking items) are answered with evidence.
2. The remaining questions are answered or consciously deferred, with a note saying why.
3. A sanitised fixture set exists.
4. The call budget has been recomputed from real counts.
5. The spike key has been revoked.

---

## 12. What I need from you

1. **Create the read-only key** (section 5.1). Tell me whether your plan allowed it, but do not send me the key.
2. **Choose 3 to 5 batches where you deviated from the recipe** (a substituted hop, a changed malt amount), so Q1 can be tested properly. Names or batch numbers are enough.
3. **Say whether I should write the scripts** for you to run locally.
