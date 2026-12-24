# Editable projects and recovery

## What travels with a project

Version 1 saves a single `.imedproj` file. It contains the original encoded image and the editable recipe, including objects outside the crop. The original can contain sensitive metadata. Share an exported image when only the visible composition should travel.

The container is a single-volume classic ZIP archive with no archive comment, trailing payload, ZIP64 or encryption. The editor writes two entries. The optional third entry is reserved for interoperability.

| Exact entry name | Contents | Upper bound |
| --- | --- | --- |
| `manifest.json` | Deflated UTF-8 JSON | 16 MiB |
| `source.image` | Original encoded bytes. The writer stores this entry uncompressed. | 256 MiB |
| `thumbnail.png` | Optional preview, ignored for rendering | 4 MiB |

The archive limit is 300 MiB. The expanded sum is limited to 280 MiB. Before constructing the ZIP entry collection the reader checks the final directory, the two or three local headers, methods, flags, name agreement and nonoverlapping payloads. The directory may occupy at most 64 KiB. Duplicate or unexpected names, paths, unsupported methods and malformed layouts are rejected. The reader validates the actual byte count and CRC-32 while streaming each entry. It copies the source into a fixed private filename, never an archive-selected path. SHA-256, byte length, MIME type, orientation and dimensions must all match the embedded original.

## Schema 1

[Document.cs](../src/Editor.Engine/Core/Document.cs) and [Package.cs](../src/Editor.Engine/Persistence/Package.cs) are the executable schema and validation rules. JSON uses camel-case property names, named enum values, GUIDs and ISO date/time values with offsets. Unknown fields, duplicate properties, unsupported numeric values and missing required constructor fields are refused. Maximum depth is 32.

| Field | Meaning |
| --- | --- |
| `schema`, `renderer` | Both equal 1. Reading either incompatible version stops before migration or editing. |
| `id`, `name`, `created`, `modified` | Stable portable identity, display name and timestamps. Each import gets a separate local recovery key. |
| `source` | Name, MIME, encoded bytes, SHA-256, raw and upright sizes in pixels and EXIF orientation 1 through 8. |
| `recipe.crop` | Normalized upright source edges. Rounding back to the native crop must reproduce the stored canonical edges. |
| `recipe.pose` | Horizontal reflection, then clockwise quarter turns. Crop and mark geometry live in the upright source coordinate system. |
| `recipe.filter`, `recipe.adjust` | One preset with 0–100 strength, plus five adjustments from −100 through 100. [Color.cs](../src/Editor.Engine/Core/Color.cs) defines the transforms. |
| `recipe.marks` | Back-to-front objects with stable IDs. Position, dimensions, rotation, reflection, RGB, opacity, line width, fill, local point lists and text attributes stay editable. |
| `fontSet` | Version 1 and the SHA-256 fingerprints of the four bundled Noto font files. |
| `revision`, `savedRevision` | The current committed revision and last explicit project save. A completed portable package has equal values. A draft may have a saved revision of −1. |
| `export` | PNG, JPEG, WebP lossy or WebP lossless, exact size, quality and JPEG background. A new project starts at native crop size. |

Local paths, storage-provider tokens, edit history, unfinished gestures and live tool previews are excluded from the package. Local locations and source identities are recorded privately for protection against accidental overwrite.

## Bounds and conversion

The input may have at most 32,768 pixels on either axis and 200 million pixels in total. Passing that check does not guarantee the decoder and output buffers fit. The planner accounts for the codec's supported sample size, output, progressive JPEG workspace, text, clipboard, encoder and safety reserve. Under normal conditions the allocation budget is the smallest of 512 MiB, 15% of physical memory and half of available physical memory. A conservative 256 MiB fallback applies if the system cannot provide those figures. This budget concerns image work. The runtime, desktop toolkit, other allocations and graphics driver contribute separately to process memory.

The writer allows up to 2,048 objects, 32,768 points per stroke, 8,192 UTF-16 code units in one annotation and 262,144 in aggregate. Text boxes are limited to 64 million native pixels each and 256 million combined. These are upper bounds. Estimated JSON cost and exact serialized size can impose tighter limits. Text uses the bundled Latin and Arabic faces and rejects unsupported visible characters. Glyphs are laid out once in source units and rasterized into tiles up to 1,024 pixels per axis. The final output is still a bounded full bitmap.

## Compatibility and migration

The 0.1.0 preview and 1.0.0 use the same schema, renderer and font identities. Opening a preview project requires validation, with no conversion of the original file. A legacy theme setting in `appearance.json` is read as a fallback. A new display selection writes `display.json` with language and text scale and leaves the old file in place.

Unknown newer versions and mismatched fonts stop with a compatibility message. There is no earlier desktop project schema to migrate. A future migration should read the original into a separate verified representation, preserve its original source and backup, and publish only after checking that a new reader can reopen it. Rollback across a future incompatible schema requires the earlier copy. Android project interchange is outside this format.

## Local storage

| Purpose | Windows under `%LOCALAPPDATA%\ImageEditor` | Linux under the relevant XDG root |
| --- | --- | --- |
| Recovery | `Data\Drafts` | `$XDG_DATA_HOME/image-editor/Drafts`, default `~/.local/share/image-editor/Drafts` |
| Display settings | `Settings` | `$XDG_CONFIG_HOME/image-editor`, default `~/.config/image-editor` |
| Locks and publication records | `State` | `$XDG_STATE_HOME/image-editor`, default `~/.local/state/image-editor` |
| Temporary cache | `Cache` | `$XDG_CACHE_HOME/image-editor`, default `~/.cache/image-editor` |

Each draft has a fresh GUID directory, immutable `source.image`, `location.json`, `manifest.json` and, when available, a validated `previous.json`. Recovery writes are serialized. The displayed status follows the newest queued write. A damaged active recipe can fall back to a previous compatible one. The reader verifies the retained image before activation. Restoring opens with fresh history. Undo retains up to 100 actions under a 16 MiB estimate.

The Home screen rebuilds its list from the draft directories. Removing a draft requires confirmation and targets only known files. Clearing the preview cache, updating or uninstalling the app leaves separately saved projects, exports, settings and drafts intact. Empty lock files can remain after leases are released. A file's presence alone is not a running lock.

## Saving safely

A named project uses a per-user writer lease. A conflicting open is read-only and can be saved separately. File identity, write time, size and SHA-256 are checked before replacement. Direct output uses a unique sibling file, flush, readback, journal, and an exclusive create or a confirmed replacement with a temporary backup. Export checks encoded format, dimensions and a bounded decode. Project save reopens and verifies the complete archive. New names do not replace existing files silently. An external change detected before publication requires another choice. A journal lets the next launch inspect the exact recorded destination and report verified completion, interruption or uncertainty. Ambiguous results never trigger a second write automatically.

Filesystem operations depend on the selected volume. The tests cover NTFS and disposable Linux filesystems. They do not establish atomic replacement guarantees for every removable, network or provider destination. Another uncoordinated writer can still race a final OS operation. Use a new filename for sensitive work. A forced termination can leave a uniquely named staging file or backup in the destination folder. The app does not delete arbitrary paths obtained from a crash journal.

For a stream-only destination, the editor stages and verifies a local file first, asks for an empty destination, checks available length/readability, and reports when the provider cannot verify the finished bytes. It records a fingerprint of the provider identity without retaining its access token. A failed transfer can leave a partial file. Inspect that destination before retrying.
