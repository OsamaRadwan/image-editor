# Windows and Linux Image Editor — Implementation Specification

**Version:** 1.0  
**Date:** 19 December 2026  
**Deliverable:** Desktop requirements, architecture, file formats, implementation milestones, and acceptance criteria  
**Status:** Proposed implementation baseline

## 1. Product goal

Build a lightweight, offline image editor for Windows and Linux using one shared application codebase. The app should open a photo or screenshot, support reversible everyday edits, retain an editable project, and export an image with predictable dimensions and quality.

This is the desktop companion to the Android image-editor specification, version 1.0. It preserves that document's editing semantics and artistic formulas while adapting the interface, storage, rendering implementation, and delivery process to desktop systems. This specification is self-contained; implementing the desktop app does not require implementing the Android app first.

The user requested a Windows/Linux version. Framework selection, operating-system baselines, feature limits, and performance budgets below are proposed design decisions. They are not measured application results.

### 1.1 Baseline decisions

| Area | Proposed choice |
| --- | --- |
| Windows | Currently serviced Windows 11 releases, x64. Record tested builds in each release. |
| Linux | Ubuntu 24.04 LTS and Debian 13, x64, with the explicitly tested desktop/session configurations below. |
| Runtime | .NET 10 LTS, with a supported servicing patch pinned for each build. |
| Interface | A mutually compatible stable Avalonia 12.x release, C#, XAML, and MVVM. |
| Rendering | Shared SkiaSharp image processing plus a shared text-layout adapter. |
| Application model | One main window and one active image project in version 1. |
| GPU | Optional acceleration for display; an available software-rendering path is required. |
| Connectivity | Editing, project saving, and local export work offline. No account or backend is required. |
| Languages | English interface initially; localized string resources, RTL-ready layout, and Arabic text support inside images. |
| Distribution | Separate self-contained Windows and Linux packages that include the .NET runtime. |

Microsoft identifies .NET 10 as an LTS release supported through **14 November 2028**; .NET 11 is the newer STS release. Choose .NET 10 for the stated baseline without calling it the newest runtime. See the [.NET support policy][dotnet-policy].

Avalonia's framework support tiers differ by operating system and distribution. The app's own release commitments must be verified on the named configurations, including distributions that the framework treats as best effort. See [Avalonia's supported platforms][platforms]. ARM64, Windows 10, musl-based distributions, and other Linux distributions are outside the initial support promise.

### 1.2 Scope boundaries

Version 1 edits one still image with crop, rotation, flips, adjustments, filters, text, drawing, and shapes. It includes desktop conveniences such as keyboard shortcuts, file drops, clipboard images, and portable editable projects.

Defer arbitrary-angle straightening, perspective correction, curves, selective adjustments, RAW development, HDR preservation, animation editing, batch processing, multiple image layers, professional blend modes, cloud sync, AI generation, object removal, background removal, plugin loading, and automatic background updating. These can be evaluated later without delaying a reliable first release.

## 2. Functional requirements

| ID | Capability | Required behavior |
| --- | --- | --- |
| FR-01 | Import | Open supported images and projects from file dialogs, local file drops, or file-manager launch arguments. |
| FR-02 | Clipboard | Paste a supported clipboard image as a new project and copy the flattened edited image. |
| FR-03 | Viewport | Fit, pan, zoom, compare, and handle display scaling without changing document geometry. |
| FR-04 | Geometry | Free/preset crop, quarter-turn rotation, flips, and aspect-preserving export resize. |
| FR-05 | Color | Five adjustments and five filters, with the same definitions as the Android specification. |
| FR-06 | Text | Editable multiline text, including English, Arabic, and mixed-direction text. |
| FR-07 | Drawing | Editable freehand strokes, arrows, rectangles, and ellipses. |
| FR-08 | History | Undo, redo, tool cancellation, and a confirmed Reset all action. |
| FR-09 | Recovery | Automatically save committed recipes and recover the last durable revision after a crash. |
| FR-10 | Projects | Save and reopen a portable editable project containing its source and recipe. |
| FR-11 | Export | Export JPEG, PNG, and explicit lossy/lossless WebP with correct dimensions and metadata. |
| FR-12 | File handling | Safe publication, collision handling, source protection, and useful storage errors. |
| FR-13 | Desktop controls | Menus, contextual controls, shortcuts, pointer interaction, and optional file associations. |
| FR-14 | Accessibility | Keyboard operation, accessible object controls, screen-reader support, and scalable interface text. |
| FR-15 | Lifecycle | Safe close/open transitions, single-writer project behavior, and interrupted-export reconciliation. |
| FR-16 | Offline privacy | No required network services, accounts, telemetry, image uploads, or persistent background process. |
| FR-17 | Performance | Bounded memory, responsive previews, explicit large-image limits, and measured release targets. |
| FR-18 | Packaging | Independently tested Windows and Linux release packages with documented native dependencies. |
| FR-19 | Maintenance | Safe schema migrations, predictable cache cleanup, and preservation of user projects during updates. |
| FR-20 | Platform consistency | Desktop projects reopen across supported Windows/Linux builds with equivalent editing behavior. |

## 3. Desktop workspace and interaction

### 3.1 Layout

Use a standard menu bar with File, Edit, View, Tools, and Help. Put frequent actions in a compact toolbar. The central area contains the image canvas, with tools on the left and the current tool's controls on the right. A status bar shows zoom, native crop dimensions, selected object, and recovery-save status.

Provide a collapsible object list for selecting and ordering text, strokes, and shapes. This is an annotation list, not a general image-layer system. Support light, dark, and system themes; interface themes must not change edited pixels.

Home shows Open image, Open project, and recent recovery drafts. A draft can be reopened, renamed, or deleted. Display its storage use where useful. Deleting a recovery draft removes only its app-owned source and recipe, after confirmation; saved project files, exported images, and external originals remain intact.

### 3.2 One active document

Opening another image, pasting an image, dropping a file, or receiving an Open with request follows one transition path: resolve the current tool session, run the same modified-project Save Project / Keep Recovery Draft / Cancel decision used for Close, preserve the chosen recovery state, then open the requested document. Cancel leaves the current document active. Never silently replace the current composition.

If several files are dropped or passed at launch, show a compact Choose one list. Cancel leaves the current project open. Do not decode all dropped images merely to show the list.

Prefer one application instance per user, with subsequent launch requests forwarded to the existing instance. Preserve the current editor when forwarding. Keep any local IPC channel restricted to that user, and treat supplied paths as data rather than executable command text. A project lock still protects against other application versions or processes opening the same saved project for writing.

### 3.3 Tool transactions

Crop, Adjust, Filters, and text content editing use Apply and Cancel. The preview updates during the session; Apply creates one history entry, while Cancel restores the opening state. Resolve the session before exporting, copying the flattened image, saving a project, opening another document, or switching categories.

Disable project-level Undo, Redo, and Reset all while one of these tool transactions is active, so its opening-state snapshot cannot become stale. Normal text-field undo remains available and affects that field within the session. Apply or Cancel restores the usual project-history commands.

Drawing and object manipulation commit directly: one completed stroke, move, resize, or rotation is one history entry. A color choice for the next stroke is not a document change until used. An interrupted pointer gesture is canceled without removing earlier work.

Window resizing, monitor changes, minimizing, and restoring retain the active session and its opening state. A process restart restores only the last durable committed recipe, not an unfinished gesture or unapplied session.

### 3.4 Save, export, and close

| Action | Meaning |
| --- | --- |
| Automatic recovery save | Saves the committed recipe to local application data. It does not overwrite the source or a user-selected project file. |
| Save Project | Writes the editable project to its chosen location; the first use opens Save Project As. |
| Save Project As | Creates a separate portable project file. |
| Export Image | Writes flattened image pixels. It does not mark the editable project as saved. |
| Copy Flattened Image | Renders the committed composition for the clipboard, using the documented output dimensions. |

Keep two distinct states: **Recovery saved/pending/failed** and **Project saved/modified**. Exporting an image changes neither the recipe nor the explicit project-save revision.

Closing a modified document offers Save Project, Keep Recovery Draft and Close, or Cancel. If recovery itself failed, clearly state that the latest changes are not on disk; offer Retry, Stay, or an explicit Leave without saving action. Closing an unchanged saved project needs no redundant prompt.

## 4. Keyboard, mouse, clipboard, and display scaling

### 4.1 Default shortcuts

| Input | Behavior |
| --- | --- |
| Ctrl+O | Open an image or editable project. |
| Ctrl+S | Save Project. |
| Ctrl+Shift+S | Save Project As. |
| Ctrl+Shift+E | Export Image. |
| Ctrl+Shift+C | Copy Flattened Image. |
| Ctrl+V | Paste text in a text field; paste an image as a new project when Home/canvas owns focus. |
| Ctrl+Z | Undo a project action when applicable; normal text undo while entering text. |
| Ctrl+Y or Ctrl+Shift+Z | Redo, with the same focus rule. |
| Ctrl+0 | Fit the edited image to the viewport. |
| Ctrl+1 | Show Actual pixels using the display-scaling definition below. |
| Space+drag or middle-button drag | Pan the canvas, except while entering text. |
| Wheel over canvas | Zoom around the pointer. Wheel over a panel scrolls that panel. |
| Arrow keys | Move the selected annotation by one document pixel along the visible axes. |
| Shift+Arrow | Move the selected annotation by ten document pixels. |
| Delete | Delete the selected annotation when canvas/object controls own focus. |
| Escape | Cancel an active pointer gesture first, then cancel the active tool session. Never unexpectedly exit the app. |
| Enter | Apply a suitable tool; insert a newline in multiline text editing. |
| Ctrl+W | Close the active document using the normal recovery/save rules. |

Shortcuts are application-local. Do not register global hotkeys or intercept ordinary text selection, editing, clipboard, or IME commands while a text field owns focus. Menus show the shortcuts and enabled/disabled state.

### 4.2 Clipboard and drag-and-drop

Support clipboard raster images through a validated bitmap/PNG path. Preserve alpha where the offered format supports it. Create an immutable local source for a pasted image before reporting successful import. A text-only clipboard on the canvas does not automatically create a text annotation.

Copy Flattened Image uses the current crop's native dimensions by default, subject to the same memory checks as export. If a smaller size is necessary, show that size and require an explicit choice. Copy the rendered composition, not a screenshot or a zoomed preview. Exclude selection handles and editing controls.

Clipboard file formats vary across desktop environments. Use asynchronous capability checks and handle unavailable clipboard services. File-manager drops and image-byte clipboard transfer are separate supported paths; do not promise clipboard ownership after the app exits on every Linux desktop. See [Avalonia's clipboard guidance][clipboard].

Version 1 imports local files and clipboard image bytes. A dropped web URL is not downloaded. A selected remote-mounted file is handled as a storage source and may fail if that mount becomes unavailable.

### 4.3 Zoom and multiple monitors

Store canvas geometry in source-image coordinates and control sizes in logical UI units. Define Actual pixels as one image pixel per display-device pixel when the backend exposes an accurate mapping. On compositor-scaled XWayland configurations where physical mapping cannot be guaranteed, label the fallback **100% application pixels** rather than promising physical 1:1 display.

Moving between 100%, 150%, and 200% display scaling must not change crop coordinates, font sizes, brush widths, or exported dimensions. Rebuild the preview at an appropriate resolution while retaining the viewport anchor. Restore windows and dialogs within the work area of a currently connected monitor, including after a monitor is unplugged.

Provide an accessible Compare toggle and optional press-and-hold action. While active, show the upright original fitted to the canvas, including its original framing and without edits or annotations. Releasing or disabling Compare restores the exact preceding edit state and viewport. Comparing creates no history entry and never changes export settings.

## 5. Supported files and import workflow

### 5.1 Formats

| Format | Import | Export |
| --- | --- | --- |
| JPEG | Required for supported still-image variants, including progressive JPEG and EXIF orientation. | Required. |
| PNG | Required for supported still images, including alpha. | Required lossless output with alpha. |
| WebP | Required for supported still images; validate animation separately. | Required lossy and lossless modes on both operating systems. |
| BMP | Required for ordinary supported bitmap variants. | Deferred; PNG serves the lossless output use case. |
| GIF, animated WebP/APNG, multi-frame files | Outside the v1 editing contract. Reject detected animation without silently selecting its first frame. | Deferred. |
| HEIC/HEIF, AVIF, TIFF, RAW/DNG, SVG, PDF, PSD, ICO | Deferred until a consistent packaged codec and its tests exist on both platforms. | Deferred. |
| `.imedproj` | Proposed desktop editable-project package, defined in Section 9. | Save Project creates this format. |

A format enumeration is not proof that the shipped native codec can encode it. Validate actual decode and encode capabilities in the packaged application. Do not make Linux support depend on a codec extension installed only on the development Windows machine.

### 5.2 Source validation and retention

Use Avalonia's storage abstraction for dialogs and check its open/save capabilities and cancellation results. Treat the returned storage item or stream as authoritative; a normal local path may not be available in every provider or sandbox context. See [StorageProvider][storage].

Copy a successfully selected source into durable local project storage. Validate actual format, dimensions, source size, and supported bit depth before expensive allocation. During copying, enforce the encoded-size limit even if a provider reports no reliable length. Compute a SHA-256 fingerprint while streaming, and remove incomplete imports on failure.

The private copy is immutable. Later deletion, modification, or disconnection of the external original does not change an already imported draft. Explicitly importing a changed image creates a new project.

Start with proposed limits of **256 MiB encoded source size**, **200 million decoded pixels**, and **32,768 pixels per side**. Use checked 64-bit size calculations. These are input validation limits, not a promise of full-resolution rendering; the memory admission policy remains separate.

### 5.3 Decoder contract

Use `SKCodec` or an equivalent tested adapter to inspect dimensions, encoded origin, color information, and frame metadata. Apply EXIF rotation and mirroring exactly once and test all eight orientations. The [SKCodec reference][codec] documents these inspection points.

Use codec-supported sampled dimensions. A decoder can reject an arbitrary requested scale with `InvalidScale`; a fallback to full decoding must first pass the memory planner. See [GetPixels behavior][decode-scale]. A lower-resolution export does not help if its decoder still requires an unsafe full-size source allocation; in that case, refuse clearly until a suitable decoding path exists.

Do not treat every frame count other than one as invalid: SkiaSharp documents zero for a single-frame image. Combine codec/container animation information with the declared supported-format policy. See [FrameCount][frame-count].

## 6. Editing behavior and shared numerical definitions

### 6.1 Geometry

Support Free, Original, 1:1, 4:3, 3:4, 16:9, and 9:16 crop presets. Crop clips the visible region without deleting pixels or annotation data outside it. Reopening Crop can expand the selection back toward the source bounds.

Rotate in 90-degree steps and flip horizontally or vertically in the current visible axes. These operations transform the whole composition, including text and drawing. Pan, zoom, and monitor changes affect only the viewport.

Store a canonical upright source coordinate system, a normalized crop rectangle, and a separate affine image transform. On crop commit, round mapped nonnegative pixel boundaries with `floor(value + 0.5)`, clamp them to source bounds, and enforce at least one pixel in each dimension. Persist the snapped rectangle. Quarter turns swap native output width and height; preset ratios may differ by one pixel after rounding.

Resize is an export setting. Keep aspect ratio locked, calculate the other dimension using the same rounding rule, and disallow upscaling in v1. Default to native cropped dimensions when supported. Changing output dimensions must scale the image, text, strokes, and shapes together.

### 6.2 Adjustments and filters

Provide brightness, contrast, saturation, warmth, and tint sliders from -100 to +100, with zero neutral, numeric entry, and independent resets. Normalize their values to -1 through +1 for the following formulas. RGB values use the 0–255 scale, with alpha preserved.

| Control | Definition |
| --- | --- |
| Brightness `b` | Add `127.5 × b` to each RGB channel. |
| Contrast `c` | Set `k = 1 + c`; output `127.5 + k × (channel − 127.5)`. |
| Saturation `s` | Set `q = 1 + s`; compute `L = 0.2126R + 0.7152G + 0.0722B`; output `L + q × (channel − L)`. |
| Warmth `w` | Add `20w` to red and subtract `20w` from blue. |
| Tint `t` | Add `10t` to red and blue, and subtract `20t` from green. |

| Filter | Full-strength definition |
| --- | --- |
| Monochrome | Set R, G, and B to the luminance `L` above. |
| Sepia | Multiply RGB by rows `(0.393, 0.769, 0.189)`, `(0.349, 0.686, 0.168)`, and `(0.272, 0.534, 0.131)`. |
| Warm | Scale RGB by `(1.06, 1.00, 0.94)`, then add `(4, 0, −4)`. |
| Cool | Scale RGB by `(0.94, 1.00, 1.06)`, then add `(−4, 0, 4)`. |
| Soft | Apply contrast factor 0.90 around midpoint 127.5. |

Blend the preset matrix with identity using a 0–100 strength control. A new preset replaces the old one; zero strength equals None. Apply the preset, then saturation, warmth/tint, contrast, and brightness. Combine affine operations and clamp RGB once after the combined transform. Reset Adjustments leaves the preset intact.

These are versioned artistic definitions, not calibrated exposure or color-temperature measurements. Keep them unchanged across the desktop platforms. Verify the selected binding's matrix order and translation units against the [SkiaSharp color-matrix API][color-matrix] and reference patches instead of copying untested backend code.

### 6.3 Text, drawing, and shapes

Text supports multiline content, left/center/right alignment, normal/bold bundled font choices, color, opacity, size, position, rotation, and deletion. Store text box width and font size in source pixels. New text appears upright in the current view; later image rotation or flipping transforms it with the composition.

Drawing supports color, width, and opacity with round caps and joins. Convert an on-screen brush width into source units when a stroke starts; later viewport changes do not alter it. Support selecting/deleting a whole stroke and Undo stroke. Partial erasing and removing photo pixels remain deferred.

Shapes are arrows, rectangles, and ellipses with editable geometry, stroke style, and opacity. Rectangles and ellipses may have solid fills. New annotations appear above older ones; Bring forward and Send backward change their order. Selection handles and text cursors are never part of export.

### 6.4 History

Use command changes or compact recipe deltas. Never keep one full-resolution bitmap per undo action. Retain up to **100 actions within a 16 MiB history budget**; evict old undo records when necessary without deleting visible objects. One hundred ordinary actions on the standard fixture is a target, not a guarantee for unlimited drawing complexity.

Apply is one entry, each completed stroke is one entry, and one continuous object manipulation is one entry. Cancel and viewport changes add none. A new action after Undo clears Redo. Undo/redo survives window changes within the running process; reopening a recovered project starts a fresh history.

Reset all restores the imported image and removes edits after confirmation. It is undoable while the required history record fits the documented budget.

## 7. Architecture and dependencies

### 7.1 Shared code and operating-system adapters

Use C# for the domain model, command handling, persistence, export orchestration, and application shell. Keep UI bindings thin. Native image work belongs in a renderer with explicit allocation and lifetime rules. Use constructor injection; a large service framework or web application stack is unnecessary.

The shared processing engine should use SkiaSharp rather than a Windows-only drawing dependency. Microsoft documents `System.Drawing.Common` as Windows-specific; it is not the shared Windows/Linux foundation here. See [the compatibility guidance][system-drawing].

| Component | Responsibility |
| --- | --- |
| `Editor.Core` | Immutable recipe, validation, edit reducer, history, geometry, and artistic formulas. |
| `Editor.Rendering` | Decode planning, Skia image processing, composition, and preview/export production. |
| `Editor.Text` | Shared text layout and rasterization using pinned fonts and source coordinates. |
| `Editor.Persistence` | Recovery manifests, source storage, project packages, version migrations, and locks. |
| `Editor.Export` | Immutable export requests, staging, verification, publication, and reconciliation. |
| `Editor.Desktop` | Avalonia views, view models, menus, accessible controls, and input routing. |
| `Editor.Platform` | File dialogs, clipboard, known folders, launch arguments, display information, and filesystem publication. |

These are responsibility boundaries. Start with a small number of projects and use namespaces where separate assemblies offer no practical benefit.

```mermaid
flowchart TD
    UI["Desktop controls"] --> C["Editor state and commands"]
    C --> H["Undo and redo"]
    C --> R["Versioned recipe"]
    R --> P["Recovery and project storage"]
    P --> S["Immutable source"]
    R --> E["Shared renderer"]
    S --> E
    T["Text layout"] --> E
    E --> V["Preview"]
    E --> X["Export publication"]
    UI --> A["Windows and Linux adapters"]
```

### 7.2 Threading and dependency policy

Run file I/O, decoding, image processing, encoding, and hashing away from the UI thread. Keep one active heavy image job, cancel superseded preview work, and discard stale results by revision ID. UI state updates return through the Avalonia dispatcher.

Do not access UI-owned graphics resources from arbitrary worker threads. Prove text-layout/offscreen-rendering thread requirements during M0; schedule any required UI-thread work in bounded pieces. An off-thread export must not quietly marshal a large full-image render onto the UI thread and freeze controls.

Pin compatible versions of Avalonia, SkiaSharp, its native assets, and any text dependencies together. Inspect transitive dependencies before upgrading the graphics stack. Record SDK and package versions, licenses, native binaries, and font versions in the build manifest.

Native AOT, trimming, and single-file packaging are later optimization candidates. First establish a correct self-contained folder build; enable an optimization only after its reflection, serialization, fonts, native loading, startup, and size effects are tested on both platforms.

## 8. Rendering, text, and color

### 8.1 Rendering order

The visible contract is: decode and orient the source; convert to the working color space; apply filter and manual adjustments to the photo; composite annotations; apply global rotation/flips/crop; resize; flatten alpha for JPEG; encode.

Transforms can be combined into a direct destination render to avoid extra full-image buffers. The order's visible meaning must remain unchanged: photo adjustments do not recolor annotations, cropping does not delete object data, and global geometry affects the entire composition.

Preview and export use the same recipe and operation definitions. Keep source, geometry, viewport, and output-size transforms separate. Map pointer input through inverse viewport/image transforms before writing coordinates. Never export the visual contents of the application window.

### 8.2 Text adapter

Use one text-layout path for annotation preview and export. A proposed implementation is Avalonia `TextLayout` for wrapping, direction, and metrics, drawn into tightly bounded transparent offscreen text surfaces, then transferred to the Skia compositor. The relevant APIs are [TextLayout][text-layout] and [RenderTargetBitmap][text-bitmap].

Lay out in source units before applying preview/export scaling. Re-rasterize at the required scale; do not magnify an old preview bitmap. Copy pixels with the actual row stride, channel order, alpha representation, and color-space declaration. Include both offscreen and transfer buffers in the memory plan, and tile oversized annotation bounds when the adapter supports that safely.

Bundle a small licensed Latin/Arabic font set, with explicit fallback and stable font IDs. Record font-file fingerprints in project metadata. Avalonia supports [embedded font files][fonts]. Do not silently substitute a font that changes wrapping when reopening a project; preserve supported historical font versions or report a compatibility problem.

Test Arabic shaping, mixed-direction paragraphs, numbers, alignment, line breaks, keyboard input, and IME composition. M0 must validate the adapter's thread affinity, alpha transfer, allocation limits, and preview/export agreement before its design is treated as proven. Raw character drawing is not an adequate substitute for this layout behavior.

### 8.3 Color and precision

Use an SDR sRGB, 8-bit-per-channel working image in v1, with correctly declared premultiplied alpha where the renderer requires it. Honor supported embedded profiles during conversion. For untagged standard RGB sources, document the sRGB assumption. Skia's [color-management documentation][color] explains its color-space and alpha behavior.

Convert supported wide-gamut images to sRGB and explain the conversion. Reject unsupported CMYK, HDR/gain-map, or high-bit-depth variants unless a tested conversion path is implemented. Keep the original source unchanged. Do not attach an original profile to pixels already converted into a different space.

Preserve transparency in PNG and WebP. For JPEG, flatten against a user-selected color, default white. Test translucent edges and annotation tiles for halos. Use filtered resizing and avoid intermediate JPEG re-encoding.

The release promises standard sRGB output; professional monitor profiling, HDR display fidelity, print proofing, and cross-device bit-identical rasterization are outside v1. Display scaling and theme changes must never alter output pixels.

## 9. Project files, recovery, and local storage

### 9.1 Portable editable project

Use the proposed extension `.imedproj` for a ZIP container with exactly these known entries in schema version 1: `manifest.json`, `source.image`, and optional `thumbnail.png`. The manifest supplies the actual source MIME type. Store already-compressed source bytes without unnecessary archive recompression.

| Manifest group | Required data |
| --- | --- |
| Identity | Project UUID, name, schema version, created/modified UTC times. |
| Source | MIME type, supplied name, encoded size, SHA-256, raw/upright dimensions, orientation policy. |
| Recipe | Crop, affine image transform, adjustment values, filter ID/version/strength, ordered annotations. |
| Text assets | Bundled font IDs, versions, fingerprints, layout properties, and explicit fallback policy. |
| Revisions | Current edit revision, saved project revision, renderer-definition version. |
| Preferences | Project export format, dimensions, quality where applicable, and JPEG background. |

The package contains the retained original image, so it is suitable for further editing. Export Image produces the flattened result for ordinary sharing. App-bundled fonts remain application assets; the v1 package does not accept arbitrary font binaries.

Reject path traversal, duplicate entry names, unexpected entries, encrypted archives, unsupported future schemas, and invalid/nonfinite recipe values. Proposed limits are 300 MiB archive size, 280 MiB total expanded content, 256 MiB source, 16 MiB manifest, and 4 MiB optional thumbnail. Enforce limits while reading, not only from ZIP declarations.

Apply the recipe-size limit during editing as well as import. Reject a commit that would exceed the supported serialized manifest size while preserving the previous valid state; do not accept an unsavable project and discover the limit only at Save. Bound stroke sampling and annotation buffers, and report a complexity limit without silently deleting existing content.

Before publishing Save Project, validate the generated archive with the same entry, size, schema, and fingerprint rules used by its reader. If validation fails, retain the existing project file and recovery draft and identify the failed limit. A build must not produce a project that its own reader rejects.

Windows and Linux builds using the same supported schema, renderer definitions, and fonts must reopen the package consistently. Compatibility with the Android app is a future explicit interchange feature; similar recipe semantics do not make its current storage format interchangeable automatically.

### 9.2 Recovery storage

Keep each recovery project as a durable source plus a small recipe and previous valid recipe backup. Autosave the recipe after committed changes; do not rebuild a large project ZIP on every slider application or stroke. Write revisions through a serialized queue and prevent an older write from replacing a newer one.

Write a temporary sibling manifest, flush and close it, then use the tested local replacement path. Update the Recovery saved indicator only after successful persistence. The guarantee is the last durable committed revision; unapplied changes or a write interrupted before completion may be lost.

Recover from the last valid backup if the active manifest is corrupt. Preserve sources and backups during migrations. Unknown newer schemas open with an explanation and are not rewritten. A recovery index must be rebuildable from project manifests, and regenerable thumbnails must not be the only source of project state.

### 9.3 Operating-system locations

On Windows, resolve the user's Local Application Data directory through platform APIs and use an application-specific child directory. Never require ordinary users to write under Program Files or run the editor as administrator.

On Linux, honor valid absolute XDG paths and their standard fallbacks. The [XDG Base Directory Specification][xdg] distinguishes these categories:

| Content | Linux location category and fallback |
| --- | --- |
| Sources and durable recovery recipes | `XDG_DATA_HOME`, normally `~/.local/share`, under `image-editor`. |
| Settings | `XDG_CONFIG_HOME`, normally `~/.config`, under `image-editor`. |
| Recent-file history and window state | `XDG_STATE_HOME`, normally `~/.local/state`, under `image-editor`. |
| Regenerable previews and thumbnails | `XDG_CACHE_HOME`, normally `~/.cache`, under `image-editor`. |

Save user-chosen project packages and exported images where the user selects. Cache cleanup never deletes recovery sources or recipes. Show local draft storage use and let the user delete drafts explicitly. Updates preserve user data; uninstall behavior is documented and does not remove saved projects or exported images.

Retain recovery drafts and settings by default during uninstall. An installer may offer an explicit, initially unselected Remove local application data option. Removing a portable Windows folder or Linux extracted archive leaves normal user-data directories intact. Any application-data removal excludes user-selected project packages and exported images stored elsewhere.

## 10. Filesystem safety and export publication

### 10.1 Paths and ownership

Support Unicode names, spaces, Arabic text, long paths where supported, read-only sources, removable drives, and mounted filesystems. Respect the actual filesystem's case rules; do not lowercase all paths or compare every Linux path as though every mounted filesystem were identical.

Resolve relative launch arguments using the launching context before forwarding them. Treat symbolic links and hard-link aliases as possible references to the same file. Protect the imported original and app-owned source using canonical paths and file identity where available. If distinct output ownership cannot be established safely, require a new filename.

Use a writer lock for an open named project. A second writer opens read-only or saves a separate copy. Detect external project changes before replacement and provide Save As or reload choices; never reload external changes over active edits automatically.

### 10.2 Export settings

| Format | Settings |
| --- | --- |
| JPEG | Quality 1–100, default 90; opaque output with an explicit background for alpha. |
| PNG | Lossless, preserving alpha; no visual-quality slider. |
| WebP lossy | Explicit lossy encoder mode, quality 1–100, default 90. |
| WebP lossless | Explicit lossless mode; no misleading visual-quality slider. |

Use the format-specific [SkiaSharp encoder options][webp-options] and check the success result from the [encoding API][encode]. Prefer writing encoded bytes to a stream to avoid retaining a second large compressed output unnecessarily. This does not eliminate the renderer's full pixel buffer.

Default to the source stem plus `_edited` and the actual format's extension. Keep MIME type, extension, and bytes consistent. Show final pixel dimensions and actual output size after completion. Choose a new name on collisions by default; replacing an existing exported image requires explicit confirmation.

### 10.3 Direct filesystem publication

For supported local filesystems, stage the complete output in a unique sibling file in the destination directory. This avoids a cross-volume move during final publication. Persist an export journal with request ID, project revision, final path, staging path, settings, and staged size/fingerprint.

Encode, apply metadata policy, flush, close, and verify image type and expected dimensions with a bounded decode. For a new output, publish with a no-overwrite operation so a file created by another program during rendering is not silently replaced. A late collision returns a new-name or replacement choice.

For explicit replacement, record the confirmed target's identity and version evidence, recheck before publication, and use a tested replacement operation that preserves the previous version on failure. Keep a recovery backup until the result is confirmed. Ordinary pre-checks are not a universal compare-and-swap guarantee against external writers; on destinations without adequate coordination or replacement guarantees, use Save As to a new file.

Apply the same staging and conflict rules to Save Project. Do not delete the old project and then attempt an unprotected copy. Microsoft documents cross-volume movement as copy/delete, and copy-overwrite can leave partial files after a crash; a generic `File.Move` call is not a universal atomic-save guarantee. See [File.Move][file-move]. State publication guarantees only for the filesystems and paths actually tested.

### 10.4 Streams, interruptions, and cancellation

If a provider supplies only a writable stream, create and validate a local staged output first, record the exact destination identity before copying, then copy and close it. Best-effort cleanup may leave an incomplete remote/provider file when deletion is unavailable. Report this instead of claiming an atomic save or success.

Track Preparing, Rendering, Encoding, Publishing, Succeeded, Failed, Canceled, Interrupted, and Outcome unknown. After a restart, inspect the exact recorded target before retrying. If its staged fingerprint and completion status are confirmed, reuse that success. If the destination is inaccessible or ambiguous, require a deliberate retry or different destination rather than silently creating another export.

Cancellation before publication prevents success and removes owned temporary data at the next safe point. An encoder may not cancel immediately; show Canceling while it finishes safely. Once final publication or provider write completion has committed, report Saved; a late Cancel must not delete a completed image.

Version 1 performs one export at a time and temporarily disables recipe editing during it. Closing during export offers Wait, Cancel export, or Return to editor. Do not create a hidden background service to continue after exit. After a crash or forced termination, offer recovery from the saved recipe and reconcile the export journal.

### 10.5 Metadata

Encode a fresh image without original GPS, camera identifiers, embedded original thumbnails, or edit-history data. Preserve only required format/color information and correct dimensions. Write upright orientation or omit a stale orientation tag after baking the transform into pixels.

A future Keep metadata option needs an explicit allowlist. In v1, sharing or copying the edited image never includes the recovery project or retained original automatically.

## 11. Memory and performance policy

### 11.1 Account for native memory

Compute actual image allocation using row stride × height and the actual pixel format. Include managed buffers, native Skia resources, GPU textures, text tiles, staging copies, and encoder work. A small managed GC heap does not establish a small process footprint.

For tightly packed four-byte pixels, the calculated minimum pixel memory is:

| Image | One buffer | Two buffers |
| --- | ---: | ---: |
| 4,000 × 3,000, 12 MP | 45.78 MiB | 91.55 MiB |
| 8,000 × 6,000, 48 MP | 183.11 MiB | 366.21 MiB |
| 10,000 × 10,000, 100 MP | 381.47 MiB | 762.94 MiB |

One MiB is 1,048,576 bytes. These numbers exclude row padding and all nonpixel overhead. Color conversion from a larger pixel format can temporarily need additional allocations; inspect the actual decoded configuration before allocating the next buffer.

### 11.2 Admission and previews

Start with a decoded-image allocation budget no higher than the smallest of **512 MiB**, **15% of physical RAM**, and **50% of currently available RAM**, as reported by the platform adapter. Include all concurrently live image/text buffers in that budget and reserve additional headroom for the UI, runtime, and codecs. If memory availability cannot be determined reliably, use a conservative 256 MiB cap. These are initial policy values to validate, not guarantees that allocation cannot fail.

Use sampled interaction previews around a 1,024-pixel long edge and settled previews up to 2,048 pixels, increasing only when justified by viewport size and available budget. Cancel obsolete renders and apply results only for the matching revision. Reuse safe scratch buffers, but never modify or dispose a bitmap still referenced by the UI compositor.

Use a bounded full-output bitmap backend initially. A 48 MP export is a reference-device test case, not a universal promise. If the source/destination plan exceeds the budget, offer explicit smaller output dimensions where the decoder supports that path. If it cannot, refuse safely. Do not silently downscale or repeatedly retry the same failed allocation.

Dispose codecs, images, surfaces, paints, paths, text layouts, and streams according to their ownership. Release document resources when switching or closing. Do not use forced garbage collection as normal workflow. Tile decoding alone is not a streaming export engine; supporting arbitrarily large outputs requires a separately validated renderer and encoder.

### 11.3 Proposed benchmark targets

Measure each operating system separately using an 8 GB RAM, SSD, x64 reference machine and a 4 GB compatibility machine. Record CPU, GPU/driver, RAM, OS build, Linux session/backend, monitor scaling, package size, and build settings. Use a release build without a debugger.

| Metric | Initial target |
| --- | --- |
| Compressed release download | At most 100 MiB per architecture/package, including its runtime and required assets. Report extracted size separately. |
| Cold launch | p95 at most 2 seconds to a usable window across 30 launches. |
| First editing preview | p95 at most 1.5 seconds for a local 12 MP source after retained-source copying completes. |
| Interactive adjustment | p95 at most 100 ms from input to visible 1,024-pixel preview. |
| Settled preview | p95 at most 300 ms for a 2,048-pixel preview. |
| Pan/zoom | At least 95% of frames within 16.7 ms on the reference 60 Hz setup. |
| JPEG export | p95 at most 3 seconds for 12 MP at quality 90 to local storage, across 20 runs. |
| Idle memory | Target at most 180 MiB resident working set/RSS with no document open. |
| Export memory | Target at most 400 MiB resident working set/RSS for the 12 MP test and 750 MiB for an admitted 48 MP test. |
| Idle CPU | Target less than 1% total machine CPU on average over 60 seconds with no active operation. |

Use an uncropped 4,000 × 3,000 source with adjustments, one text object, ten strokes, and two shapes for the 12 MP benchmark. Cropped exports are timed separately at their native crop dimensions; do not upscale them to retain a 12 MP label. Software-rendering, remote-session, PNG, and large-image results must be reported separately from the primary hardware-accelerated reference.

Self-contained .NET packaging trades a larger download for no runtime installation at first launch. The selected stack is a maintainable baseline, not a claim of the smallest possible executable. If a target is missed, profile the cause and optimize or explicitly revise the requirement before release.

## 12. Windows and Linux integration

### 12.1 Windows

Use standard window behavior, supported DPI awareness, file dialogs, and keyboard conventions. File associations and Open with integration are opt-in. A portable ZIP must launch without installation or administrator rights; it still stores recovery data in the normal user-data directory unless a separate portable-data mode is deliberately implemented later.

Provide Open exported image and Show in folder. Invoke the platform launcher with safely separated arguments, not an interpolated shell command. Test file locks, antivirus-induced access failures, Unicode paths, and long-path errors with useful recovery messages.

### 12.2 Linux

Use **X11/XWayland as the initial release backend**. Avalonia documents X11 as its default and native Wayland as an opt-in backend starting with 12.1. Native Wayland remains a separately qualified option because backend capabilities must be tested. See [Avalonia's Linux guide][linux].

Qualify Ubuntu 24.04 LTS GNOME under X11 and Wayland-with-XWayland, plus Debian 13 GNOME with the packaged X11/XWayland path. Record the actual tested compositor/session versions. Do not advertise support for Wayland-only environments without XWayland until native Wayland passes the complete acceptance set.

Include a software-rendering fallback for a failed GPU initialization, virtual machines, and remote sessions. Test dialogs, drag-and-drop, clipboard, pointer capture, keyboard input, IME, fractional scaling, and screen-reader behavior on the exact selected backend.

Provide optional per-user `.desktop` launcher and MIME registration. Do not require root for ordinary execution. Use XDG storage locations and an appropriate D-Bus/portal environment where needed. A sandboxed Flatpak release is a later packaging milestone because it adds permission and portal behavior that needs separate tests.

### 12.3 Accessibility

Give controls meaningful labels, visible focus, current-value announcements, and predictable tab order. Provide numeric crop/output controls and an accessible annotation list with move, resize, rotation, order, and delete actions. Core edits must not require precise mouse dragging.

Test Narrator or NVDA on Windows and Orca on the supported Linux backend. Avalonia documents Windows UI Automation and Linux AT-SPI2, but application controls and backend integration still require verification. See [Avalonia accessibility guidance][accessibility]. Test high contrast, 200% interface text size, RTL layout, and dialogs on small displays. Selection color alone is insufficient to convey state.

## 13. Packaging, updates, and privacy

Publish separate self-contained **`win-x64`** and **`linux-x64`** folders. Baseline deliverables are a Windows ZIP, a Windows per-user installer, and a Linux `.tar.gz` with an optional per-user launcher integration step. Choose additional formats such as MSIX, `.deb`, AppImage, or Flatpak only after their specific installation/update behavior is tested.

Self-contained publishing includes .NET but not every native operating-system dependency. Verify clean machines without a developer SDK, and document any required distribution packages. See [.NET publishing guidance][publishing]. Application releases must carry servicing updates for bundled runtimes and libraries; do not depend on an unrelated globally installed runtime to update the private copy.

Use matching SkiaSharp/native asset variants and verify the published native binaries. The regular Linux assets provide fontconfig integration; a package named NoDependencies does not mean the complete GUI application has no Linux system requirements. Follow the [SkiaSharp package guidance][native-assets], and do not mix conflicting native variants.

Release artifacts include dependency/font notices, checksums, build metadata, and documented installation steps. Sign Windows release packages through the chosen release process where available; signing credentials are deployment inputs, not something embedded in source control. Validate install, launch, update, rollback/migration behavior, and uninstall retention.

No automatic network calls, cloud backups initiated by the app, online font fetching, telemetry, advertisements, account screens, startup tasks, background polling, or tray service are required. Updates can be distributed as downloaded packages and installed explicitly. User-controlled operating-system backup or sync remains outside the app's control.

Keep diagnostics local and omit image contents, annotation text, location metadata, and sensitive source paths. Provide a deliberate diagnostic-export action only if needed during support. Clear cache removes regenerable data; deleting recovery projects requires an explicit action.

## 14. Errors and recovery behavior

| Scenario | Expected behavior |
| --- | --- |
| Open/paste canceled | Preserve the current document and do not create an empty project. |
| Unsupported or corrupt input | Explain the format/limit problem; keep the editor responsive. |
| Remote or removable source disappears during import | Cancel import and remove its partial private copy. |
| External original changes after import | Continue using the retained immutable source. |
| Recovery write fails | Show Recovery failed, retain current state, and offer Retry. |
| Project is locked or externally changed | Offer read-only access, Save As, or explicit reload without overwriting edits. |
| Output name collides at commit | Stop publication and request a new name or explicit replacement. |
| Disk full, access denied, or destination removed | Preserve draft and prior target; report failure and a recovery action. |
| Full-size render exceeds memory budget | Offer a supported smaller plan or controlled refusal before allocation. |
| Native encoder does not cancel immediately | Show Canceling and avoid premature publication/success. |
| Process ends during export | Reconcile the exact journaled target; retain Outcome unknown if verification is unavailable. |
| Project schema/font version is unsupported | Explain compatibility and retain original package bytes. |
| GPU backend fails | Use the tested software path or report a precise startup failure. |
| Monitor disappears | Move the window and dialogs to a connected monitor's visible work area. |

## 15. Acceptance tests

Use licensed or self-generated fixtures: 12 MP and 48 MP photos, a panorama, a transparent PNG, semitransparent edges, BMP variants, screenshots, all EXIF orientations, color-profile examples, English/Arabic text, corrupt files, animation, and malformed project archives.

| ID | Coverage | Acceptance result |
| --- | --- | --- |
| AT-01 | FR-01, FR-12 | File dialog, local drop, and file-manager launch import the same source correctly; the original remains unchanged. |
| AT-02 | FR-01, FR-15 | A multi-file drop while editing offers Choose one or Cancel and preserves the current project. |
| AT-03 | FR-02, FR-13 | Text-field paste remains text; canvas image paste creates a new project through the normal transition. |
| AT-04 | FR-02, FR-11 | Copy Flattened Image uses the committed composition and agreed dimensions, preserves supported alpha, and excludes editor controls. |
| AT-05 | FR-04 | All eight EXIF orientations render and export correctly, including mirrored cases and dimension swaps. |
| AT-06 | FR-04, FR-08 | Crop, rotate, flip, undo, and redo preserve the intended source region and exact rounded dimensions. |
| AT-07 | FR-05, FR-08 | Apply after many slider changes creates one history entry; Cancel restores the opening state. |
| AT-08 | FR-05, FR-20 | Identity settings, filter strength zero, preset replacement, and adjustment reset match the reference formulas on both platforms. |
| AT-09 | FR-03, FR-06, FR-07 | Pan/zoom and 100%/150%/200% monitor changes leave document coordinates, brush width, text size, and export pixels unchanged. Compare shows the fitted original and restores the previous viewport without creating an edit. |
| AT-10 | FR-04, FR-06 | Crop through text and expand/undo the crop; clipped object data remains editable. |
| AT-11 | FR-06, FR-20 | English, Arabic, numbers, mixed direction, IME input, wrapping, and alignment match preview/export with the pinned fonts. |
| AT-12 | FR-07, FR-08 | Stroke/object commit boundaries, deletion, opacity, and ordering behave consistently without exporting selection handles. |
| AT-13 | FR-04, FR-11 | Native and reduced-size export dimensions are exact; annotations scale with the photo and no upscaling occurs. |
| AT-14 | FR-11 | JPEG flattening, PNG alpha, and explicit WebP modes reopen correctly in independent viewers without edge halos. |
| AT-15 | FR-09, FR-15 | After Recovery saved, terminate/restart the process; restore the last durable composition with the documented fresh history. |
| AT-16 | FR-09, FR-15 | Delete/move the original and disconnect its drive after import; the retained recovery project still opens. |
| AT-17 | FR-10, FR-20 | Move a saved project between Windows and Linux; source fingerprint, recipe, annotation layout, and output dimensions remain consistent. |
| AT-18 | FR-10, FR-15 | Edit and export a named project, then close or replace it through Open/drop/paste. Export does not clear its modified-project state, and each transition uses the same save/recovery/cancel decision. |
| AT-19 | FR-12 | Save to read-only/full/removed storage; retain the recovery project and prior destination with no false success. |
| AT-20 | FR-12 | Create or modify the destination during export; no unconfirmed target is silently overwritten. |
| AT-21 | FR-12 | Export through canonical-path, symbolic-link, and hard-link aliases; imported-source protection applies. |
| AT-22 | FR-11, FR-15 | Cancel and terminate before/after publication; a late Cancel preserves a completed image, and uncertain outcomes do not trigger an automatic duplicate. |
| AT-23 | FR-17 | Test 12 MP, 48 MP, panoramas, and excessive inputs; allocations stay within the plan or produce explicit size choices/refusal. |
| AT-24 | FR-08, FR-17 | Repeated open/edit/export/close cycles release native resources; history limits preserve visible objects. Confirmed Reset all and its undo work within budget; project history/reset commands stay disabled during active tool transactions. |
| AT-25 | FR-03, FR-15 | Resize/minimize during a tool session and unplug a monitor; Apply/Cancel state survives and windows remain reachable. |
| AT-26 | FR-13, FR-14 | Keyboard, large text, high contrast, Narrator/NVDA, and Orca can complete import, edits, object selection, and export. |
| AT-27 | FR-18 | Clean supported machines without a developer SDK launch each package offline and complete the workflow with documented dependencies. |
| AT-28 | FR-18, FR-20 | Linux X11/XWayland paths pass dialog, clipboard, drop, IME, scaling, and accessibility tests; additional backends are qualified separately. |
| AT-29 | FR-09, FR-19 | Cache clearing, draft deletion, migration, update, and uninstall follow the declared retention rules and preserve user files. |
| AT-30 | FR-12, FR-15 | Concurrent project writers and external changes produce a lock/conflict decision instead of silent data loss. |
| AT-31 | FR-16 | With network unavailable, local import, editing, recovery, project save, clipboard transfer, and export remain functional. |
| AT-32 | FR-01, FR-10, FR-19 | Corrupt inputs, animation, archive traversal/expansion attempts, unknown schemas, unavailable fonts, and excessive recipe complexity fail clearly without damaging valid projects or accepting unsavable edits. |

Compare geometry within one output pixel after the specified rounding. For solid reference patches, allow at most one 8-bit level of rounding difference from the reference matrix. Evaluate resampling edges and text antialiasing separately. Do not require identical compressed bytes across encoder versions or universal cross-device font rasterization.

Unit tests cover recipe validation, transform order, coordinate inversion, history, size arithmetic, and migrations. Rendering tests cover codecs, profiles, alpha, text, and output settings. Integration tests cover filesystem races, crash recovery, platform services, and published packages. Manual checks cover screen readers, IME, monitors, and actual desktop environments. Stop broadening tests once the declared release gates and observed risks are resolved.

## 16. Development milestones

| Milestone | Work | Exit criterion |
| --- | --- | --- |
| M0 — Technical proof | Pin runtime/framework/native assets; prove 12 MP/48 MP decoding, orientation, color, text adapter, export, and offline startup on both OS families. | The chosen stack and memory policy are viable; package/backend limitations are recorded. |
| M1 — Desktop foundation | Main window, menus, dialogs, drop/paste, source retention, viewport, recovery manifests, and basic image export. | A source can be opened, recovered after restart, and exported with no original modification. |
| M2 — Core editing | Crop/rotation/flips, formulas, presets, tool sessions, shortcuts, history, and sizing. | Geometry/color/history tests pass with one rendering contract. |
| M3 — Annotations | Text, drawing, shapes, object ordering, accessible selection, and text/IME input. | Preview/export and Windows/Linux text behavior pass the declared fixtures. |
| M4 — Project and save reliability | Portable packages, migrations, locks, publication journals, collision handling, metadata, and interrupted-save recovery. | Project transfer and failed/uncertain save scenarios preserve valid work. |
| M5 — Performance and desktop qualification | Memory profiling, disposal, DPI, remote/software fallback, accessibility, clean-device dependencies, and all supported Linux sessions. | Measured targets and platform-specific acceptance results are recorded. |
| M6 — Release | Per-platform packaging, installer/update/uninstall tests, checksums/notices, release notes, and signed Windows artifacts where configured. | Reproducible release packages complete the offline workflow on clean supported machines. |

No calendar commitment is assumed. Estimate effort after M0, using the actual team, existing code, hardware, packaging requirements, and measured constraints.

## 17. Definition of done and handoff

Version 1 is complete when all FR-01 through FR-20 requirements and AT-01 through AT-32 acceptance cases pass on the declared platform matrix, with conditional capabilities identified explicitly. Performance targets must be measured; a missed target is optimized or formally revised before release rather than reported as achieved.

The handoff includes the application solution, reproducible build instructions, pinned dependencies, schema and migration documentation, redistributable font/fixture notices, automated tests, manual test results, performance reports, release packages, checksums, installation instructions, and known limitations.

The finished app must preserve originals, retain recoverable committed work, produce correctly sized exports, keep image processing bounded, and remain usable without a network connection. Its desktop project format is supported across the declared Windows/Linux builds. Advanced formats, native Wayland, Android project interchange, and more complex editing are separate expansions.

## 18. Source notes

Official platform and library references were reviewed on **19 December 2026**. They support API behavior and framework capabilities. The architecture, product limits, mathematical presets, platform test commitments, benchmark targets, and milestone sequence are proposed decisions. Producing this document did not implement or benchmark the application.

[dotnet-policy]: https://dotnet.microsoft.com/en-us/platform/support/policy
[platforms]: https://docs.avaloniaui.net/docs/supported-platforms
[clipboard]: https://docs.avaloniaui.net/docs/how-to/clipboard-how-to
[storage]: https://docs.avaloniaui.net/docs/services/storage/storage-provider
[codec]: https://learn.microsoft.com/en-us/dotnet/api/skiasharp.skcodec?view=skiasharp
[decode-scale]: https://learn.microsoft.com/en-us/dotnet/api/skiasharp.skcodec.getpixels?view=skiasharp
[frame-count]: https://learn.microsoft.com/en-us/dotnet/api/skiasharp.skcodec.framecount?view=skiasharp
[color-matrix]: https://learn.microsoft.com/en-us/dotnet/api/skiasharp.skcolorfilter.createcolormatrix?view=skiasharp
[system-drawing]: https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/6.0/system-drawing-common-windows-only
[text-layout]: https://docs.avaloniaui.net/api/avalonia/media/textformatting/textlayout
[text-bitmap]: https://docs.avaloniaui.net/api/avalonia/media/imaging/rendertargetbitmap
[fonts]: https://docs.avaloniaui.net/docs/styling/custom-fonts
[color]: https://skia.org/docs/user/color/
[xdg]: https://specifications.freedesktop.org/basedir/latest/
[webp-options]: https://learn.microsoft.com/en-us/dotnet/api/skiasharp.skwebpencoderoptions?view=skiasharp
[encode]: https://learn.microsoft.com/en-us/dotnet/api/skiasharp.skpixmap.encode?view=skiasharp
[file-move]: https://learn.microsoft.com/en-us/dotnet/api/system.io.file.move?view=net-10.0
[linux]: https://docs.avaloniaui.net/docs/platform-specific-guides/linux
[accessibility]: https://docs.avaloniaui.net/docs/app-development/accessibility
[publishing]: https://learn.microsoft.com/en-us/dotnet/core/deploying/
[native-assets]: https://github.com/dotnet/SkiaSharp/blob/main/documentation/dev/packages.md
