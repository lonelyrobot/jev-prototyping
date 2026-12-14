# Plan: thrift-store section and item type

## Context

`POST /category` asks Jev one Choice question with 7 flat categories. The user wants two answers for each photo: the thrift-store **section** the item belongs in, and **what the item is**.

Jev can't return free text. It has four question types (yes/no, Choice, Score, Box), and a Choice answer is always one of the caller's keys. So "what the item is" has to be a fixed list of item types, and the categories become a two-level tree. The tree is in `CategoryApi/taxonomy.json`, and the user has approved it: 14 sections and 119 item types, 5–12 per section. Every key is unique across the tree, so an item's key also identifies its section. Every section ends with an `other_<section>` item.

TypeSafe's guidance for a taxonomy is one Choice question per level, walking the tree in code (docs.typesafe.ai, "primitives/advanced" and the "hierarchical classification" cookbook). That's the approach here.

## Decisions

- **Two calls per photo, in sequence.** The first call asks which of the 14 sections the item is in. The second asks which item type it is, listing only that section's items. This costs 2 TypeSafe calls per photo instead of 1, and roughly doubles the wait.
- **Greedy, not beam search.** Follow the top section only. If the section is wrong, the item will be too. The cookbook's beam search (keep the top 3 sections and ask each one's item question) costs about 4 calls. Add it only if the test photos show wrong sections.
- **The second question says which section was chosen.** Its task is "Pick the item type of the main item in `photo`. It's in the <section label> section." The cookbook doesn't do this, but it costs nothing and gives the model context.
- **The server sends labels.** The response includes each key's label from `taxonomy.json`, so the UI doesn't duplicate 133 labels. `web/` keeps only an icon and accent color per section, 14 entries. Unknown sections still fall back to a neutral icon.
- **Keep the route `POST /category`.** The response shape changes, which breaks the contract, but the API and UI ship in one container, so they always change together. Keeping the route means `vite.config.ts` and the deploy smoke test stay the same.
- **No "who it's for" question yet** (women, men, kids). It can be a third question in the first request later, since questions in one request are answered independently.
- **No low-confidence handling.** The UI shows both confidences, and the user judges.

## Response

```json
{
  "section": {
    "key": "kitchen", "label": "Kitchen and housewares", "confidence": 0.93,
    "probabilities": [ { "key": "kitchen", "label": "Kitchen and housewares", "probability": 0.93 }, ... ]
  },
  "item": {
    "key": "pots_pans", "label": "Pots and pans", "confidence": 0.81,
    "probabilities": [ { "key": "pots_pans", "label": "Pots and pans", "probability": 0.81 }, ... ]
  }
}
```

`section.probabilities` covers all 14 sections. `item.probabilities` covers only the chosen section's items. The endpoint sorts both lists, highest first.

## Changes

### API (`CategoryApi/`)

- **`Taxonomy.cs` (new):** loads `taxonomy.json` once, at startup, as a singleton. The `_about` field is ignored. The file is copied to the output (`<Content CopyToOutputDirectory="PreserveNewest">` in the csproj), which also puts it in the Docker image. It validates the file and stops the app with a clear message if:
  - there are 0 sections or more than 255 sections, or a section has 0 or more than 255 items (the 255 is TypeSafe's limit per Choice question),
  - any key is repeated anywhere in the tree,
  - any key doesn't match `^[a-z][a-z0-9_]*$`,
  - any label or description is empty.
  It exposes the sections in file order, a section's items, and a label lookup by key.
- **`JevClassifier.cs`:** takes `Taxonomy`. It makes two `SystemOneAsync` calls with the same `photo` state. Each option's text is `"<label>: <description>"`. If either call throws `TypeSafeApiException`, it throws `ClassifierException`. It returns the new result types.
- **Result types:** `ClassifiedItem(LevelResult Section, LevelResult Item)`, `LevelResult(string Key, string Label, double Confidence, IReadOnlyList<KeyProbability> Probabilities)` and `KeyProbability(string Key, string Label, double Probability)`. These replace `CategoryResult` and `CategoryProbability`. Keep `IImageClassifier` but change its return type.
- **`Program.cs`:** sort both probability lists. Update the header comment ("which of 7 store categories").
- **`StubClassifier.cs`:** a fixed `kitchen` / `pots_pans` result with deliberately unsorted lists. Its keys must exist in `taxonomy.json`.

### Unit tests (`CategoryApi.Tests/`)

- **`TaxonomyTests.cs` (new):** the real `taxonomy.json` loads and passes validation. Separately, small inline trees fail each rule above.
- **`CategoryEndpointTests.cs`:** `FakeClassifier` returns the new shape. The tests check that both lists come back sorted and include labels.
- **Classifier wiring:** if no test covers how `JevClassifier` builds its two questions, add one that runs it against a fake `TypeSafeClient` HTTP handler. It should check that the second request lists only the chosen section's items. Do this only if the SDK makes the HTTP handler injectable; otherwise rely on `test-images.sh`.

### Test images (`CategoryApi/test-files/`)

Names become `<section>__<item>.jpg`. Rename the 7 existing images:

| Now | New name |
|---|---|
| `clothing.jpg` (sweater) | `clothing__sweaters.jpg` |
| `books.jpg` | `media__books.jpg` |
| `kitchen.jpg` (pots) | `kitchen__pots_pans.jpg` |
| `decor.jpg` (vase) | `decor__vases.jpg` |
| `art_office.jpg` (colored pencils) | `crafts_office__art_supplies.jpg` |
| `electronics.jpg` (headphones) | `electronics__headphones.jpg` |
| `sporting_goods.jpg` (basketball) | `sporting_goods__balls.jpg` |

Add one image for each new section, from Wikimedia Commons with a free license, as before: `shoes__boots`, `accessories__handbags`, `linens__towels`, `furniture__chairs`, `toys_baby__stuffed_animals`, `tools__hand_tools`, `seasonal__christmas`. Prefer a photo of the object on a plain background, and add each one to `ATTRIBUTION.md`. That makes 14 images, so `test-images.sh` makes 28 calls.

### `test-images.sh`

- Split the filename on `__` into the expected section and item.
- Report `PASS` when both match, `SECTION` when only the section matches, and `FAIL` otherwise. Only `PASS` counts as passed. The exit codes stay the same.
- Print both picks with their confidences.
- Update the header comment: two calls per image.

### UI (`web/`)

- **`api.ts`:** new types to match the response.
- **`categories.ts` → `sections.ts`:** an icon and accent for each of the 14 sections. The label comes from the API.
- **`Results.tsx`:** the headline shows the section icon, the item label ("Pots and pans") and the section label ("Kitchen and housewares"), with both confidences. Under it, the section bars (all 14), then the item bars (the chosen section's items, all of them, since there are at most 12).
- **`App.test.tsx` and `e2e/category.spec.ts`:** update to the new shape and the stub's `kitchen` / `pots_pans` result. The e2e test still checks that the API sorted the stub's unsorted lists.

### Docs

`CLAUDE.md` and `README.md`: the overview (section and item, not 7 categories), the response format, "Category options" (now `taxonomy.json`, the `<section>__<item>.jpg` names and `sections.ts`), and the number of calls per image (2) and per `test-images.sh` run (28).

## Verification

1. `dotnet test CategoryApi.Tests`
2. `npm --prefix web run lint`, `npm --prefix web test`, `npm --prefix web run build`
3. `npm --prefix web run test:e2e`
4. `CategoryApi/test-images.sh`: 28 real Jev calls. Expect most `PASS`. Any `SECTION` or `FAIL` points at a description to sharpen in `taxonomy.json`. Run it again after editing.
5. `docker build -t categoryapi .` and check that `taxonomy.json` is in the image.
6. After deploying, upload a photo from a phone and check that both answers show.

## Later

- A labeled set of about 10–20 photos per section, to measure accuracy and to compare this two-call approach with one flat question over all 119 item types.
- Beam search, if wrong sections show up.
- A "who it's for" question for clothing and shoes.
