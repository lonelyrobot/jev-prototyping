# Plan: classify item categories instead of crayon colors

## Context
`POST /color` currently asks Jev a single Choice question ("closest crayon color to the dominant color of `swatch`") with 8 options. The user wants the same pipeline to pick one of 7 item categories: Clothing, Books, Kitchen, Decor, Art and office supplies, Electronics, Sporting goods.

**Short answer to "what would it take":** the model side is small. It needs one new prompt string and a new options dictionary in `JevClassifier.cs`. Image prep, error handling, the classifier interface, the stub and DI wiring, and the 400/413/502 behavior all stay the same. Most of the work is renaming "color" to "category" across the contract, building a new UI label map, and finding 7 new licensed test images. That's roughly half a day, and most of it goes to images and the UI.

## Decisions (made; change if you disagree)
- **Replace, don't add alongside.** Swap `/color` for `/category`. Keeping both doubles the tests and the UI for a prototype.
- **Generic contract.** Keep the response shape `{ closest, confidence, probabilities[] }`. Rename the per-item field `color` to `category`, and rename the types `ColorResult`/`ColorProbability`/`IColorClassifier` to `CategoryResult`/`CategoryProbability`/`IImageClassifier`.
- **Keep the `ColorApi/` project and folder names** for now. Renaming the .csproj, folders and namespace is pure churn and can be a separate commit.
- **Option keys** must work as filenames, because `test-images.sh` matches `<key>.jpg`: `clothing`, `books`, `kitchen`, `decor`, `art_office` ("Art and office supplies"), `electronics`, `sporting_goods` ("Sporting goods").
- **No "other" option**, because the list is exactly what was given. Choice questions always force a pick, so an unrelated photo (a cat) still gets a category, usually with low confidence. If that matters, add `["other"] = "None of these"` later.

## Changes

### API (`ColorApi/`)
- `JevClassifier.cs`: rename the image reference `swatch` to `photo`. Change the task to something like *"Pick the store category that best fits the main item shown in `photo`."* Replace the 8 color options with the 7 categories. Use descriptive option values to reduce overlap, for example `"Kitchen (cookware, utensils, dishes, small appliances)"`, `"Decor (vases, frames, candles, wall art for display)"`, `"Art and office supplies (pens, paint, notebooks, staplers)"`. Ambiguous pairs are the main accuracy risk: decor vs kitchen, art/office vs books, and electronics vs kitchen appliances. Keep `Model = "jev-1.14.0"`.
- `Program.cs`: change the route to `/category` and update the header comment. The logic stays the same.
- `StubClassifier.cs`: return a fixed category result, for example `electronics` at 0.75, kept unsorted.
- `ImagePreparer.cs`: no change. Product photos fit the 280–1,568 px scaling fine.
- `test-images.sh`: change the URL to `/category` and update the comments. The `.closest`/`.confidence` parsing already works, and the `%-7s` column widens to about 14 for `sporting_goods`.
- `test-files/`: delete the 8 color JPGs and add 7 images (`clothing.jpg` and so on) from Wikimedia Commons. Prefer one clear item per photo, and rewrite `ATTRIBUTION.md`.

### Test images (Wikimedia Commons)
Picked through the Commons API. Each one should show a single obvious item that fits only its category. During implementation, view every image before committing it, download the 1280px rendition (as the color images did), and record the author, license and link in `ATTRIBUTION.md`.

| File | Commons file | License | Author | Status |
|---|---|---|---|---|
| `clothing.jpg` | Grey knitted sweater.jpg | CC BY 2.0 | Aslak Raanes | Used |
| `books.jpg` | Stack of multicolored books on a table.jpg | CC0 | Alexander Grey | Used |
| `kitchen.jpg` | Cooking pots.jpg | Public domain | Poecus | Used |
| `decor.jpg` | Ceramic vase (2024-02-06) 01.jpg | CC BY-SA 4.0 | Vyacheslav Kirillin | Used |
| `art_office.jpg` | Colouring pencils.jpg | CC BY-SA 3.0 | MichaelMaggs | Used |
| `electronics.jpg` | Sony-MDR-CD580-Headphones.jpg | Public domain | Evan-Amos | Used |
| `sporting_goods.jpg` | Basketball 03.jpg | CC BY-SA 4.0 | James Moore200 | Used |

Rejected: "Knitted Sweater.jpg" (a person wearing it, which could also read as a portrait), and PNG-only files, because `test-images.sh` only picks up `.jpg`.

Commons rate-limits its API quickly. Send one request at a time with a descriptive User-Agent, and pause between downloads.

### Tests (`ColorApi.Tests/`)
- `ColorEndpointTests.cs`: change the route to `/category` and update the `FakeClassifier` data and assertions to the renamed types and fields. `TestImages.cs` and `ImagePreparerTests.cs` don't change, because they generate solid-color images to test prep, not classification.
- `ClassifierRegistrationTests.cs`: rename the interface.

### Web (`web/`)
- `src/colors.ts` becomes `src/categories.ts`: a map from key to `{ label, accent }`, keeping the raw-key fallback. Swatches no longer mean anything, so each category gets a fixed accent color for the bar, or an emoji or icon.
- `src/api.ts`: rename the types and the `color` field to `category`, change the fetch to `/category`, and update the 502 message to "The classifier is unavailable".
- `src/Results.tsx`: use `categoryInfo`, and drop or restyle the big swatch.
- `src/App.tsx`: change the title and intro (for example "Item Category Match" and "Find out which of 7 store categories an item belongs to") and the loading text ("Checking the item…").
- `vite.config.ts`: change the proxy route from `/color` to `/category`.
- `src/App.test.tsx` and `e2e/color.spec.ts` (renamed to `category.spec.ts`): update the mocked payloads and expected labels to match the new stub.

### Docs
- `CLAUDE.md` and `README.md`: change the endpoint, describe it, rename "Color options" to "Category options", and update the image count (7).

## Result
Implemented 2026-11-11. The .NET, component and Playwright tests, lint and build all pass. `test-images.sh` passed 7/7, with confidence of 99–100%.

## Verification
1. `dotnet test ColorApi.Tests` passes, with no API calls.
2. `npm --prefix web test`, `run lint` and `run build` pass.
3. `npm --prefix web run test:e2e` passes, using the stub, with no credits.
4. `ColorApi/test-images.sh` makes 7 real Jev calls and should show 7/7. Any misses point to ambiguous category descriptions, so tune the option text and run it again.
5. Manual: `npm --prefix web run dev` and drop in a few real product photos, including an ambiguous one such as a mug or a desk lamp, to check that the confidence spread looks reasonable.
