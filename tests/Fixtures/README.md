# Test image provenance

This directory contains test data for Image Editor. It contains no user photos or third-party photo downloads.

- [generate.py](generate.py) draws the test patterns, creates profile data with Pillow and LittleCMS, writes representative stills and deliberately produces malformed or unsupported inputs. [reference.json](reference.json) records checksums and expected color samples. The checked-in set was generated with Pillow 13.0.0. Different codec builds can give different encoded bytes. Preserve the checked-in files when testing a release.
- [preview-v0.1.imedproj](preview-v0.1.imedproj) is a synthetic compatibility sample created by the previous Windows preview. It embeds a generated 800 × 600 PNG, mixed English and Arabic text and a rectangle. Its SHA-256 is `642E1AD2066B90AE0F4A8A782A44C7ECAD85388055D71FDE2F5963A573F37CCA`. Keep the original bytes for regression tests.
- The test runner generates large images, panoramas, orientation markers, interrupted writes, malformed packages and cross-platform projects in private scratch space. The 12 and 48 megapixel test sources are deterministic synthetic scenes. Their encoding costs can differ from camera photos.
- The application fonts and native components have separate [redistribution notices](../../packaging/Notices). Test data and test tools stay outside the application distributions.
