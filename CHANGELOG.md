# Changelog

## [0.1.0] - 2026-08-02

First release.

### Added
- LAS 1.0 - 1.4 header parsing, including the 64-bit point count introduced in 1.4
- Point Data Record Formats 0 - 10, with per-format field offsets for colour and classification
- Extra Bytes handling (stride is taken from the header, never assumed)
- Detection of LAZ-compressed payloads in files named `.las`
- Coordinate anchoring: coordinates are read in double precision and shifted to a
  tile-local origin before narrowing to float32
- Survey axis order: EPSG code read from VLR/EVLR, with a suggested axis order and a
  manual override
- Colour sources: RGB, elevation, intensity, classification
- 8-bit / 16-bit colour depth detection
- LOD levels generated at import time, selected per camera at render time
- Multi-tile layout against a shared origin

### Known limitations
See README.
