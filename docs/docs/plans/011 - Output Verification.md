# Output Verification

## Overview
A runner writes each encode straight to its final path and reports "Finished" when HandBrake exits 0. Nothing checks
that the file is complete or decodable, so a truncated or corrupt encode reaches the library unnoticed.

With this feature the server checks every encoded file — its length first, then a full ffmpeg error scan — and only
then moves it from the output root (the "tracks" folder) into the **library**: the folder of its category (Anime,
Anime Movies, Shows or Movies) on one of the library roots. Bad files are encoded again automatically, and only the
bad tracks of a job are re-encoded.

## Business Domain
Encode queue / post-encode processing.

## Goals
- Encoded files are checked by the **server**, through a queue that handles **one file at a time**.
- The length is checked before the (expensive) error scan.
- Good files are moved into the library; the copy in the output root is deleted.
- Anime only goes to the Anime / Anime Movies folders, shows only to Shows, movies only to Movies. The server decides
  the category itself (TVDB / OMDb); a job it cannot classify keeps its verified files in the output root until a
  person chooses.
- The library spans several roots (drives): a title joins its existing folder, a new title goes to the root with the
  most free space.
- Bad files are re-encoded automatically, bad tracks only, up to a retry limit; then the job fails with a reason per file.
- The queue survives a server restart.
- Off by default: nothing changes until library roots are chosen.

## Non-Goals
- Verifying Jellyfin-sourced jobs (encoded to a temp folder and uploaded over SFTP by the runner).
- Verifying on the runner (ffmpeg stays a server-only dependency).
- Comparing picture or sound quality with the source.
- Categories beyond the fixed four, or moving files that are already in the library.

---

## Architecture / Design

### Flow
```mermaid
sequenceDiagram
    participant R as Runner
    participant S as Server API
    participant W as OutputVerificationWorker
    participant F as Filesystem
    R->>F: encode track into the output root
    R->>S: POST api/runner/items/{id}/outputs (track, angle, path, expected length)
    S->>S: EncodeOutputFile row = Pending
    R->>S: PUT status Finished
    S->>S: job = Verifying (it has output rows)
    loop one file at a time, oldest first
        W->>F: ffmpeg -i (length), then ffmpeg -v error … -f null (errors)
        alt good, category known or detected
            W->>S: row = Verified
            W->>F: copy to root/category folder, check size, delete source
            W->>S: row = Copied (+ destination)
        else good, category unknown
            W->>S: row = AwaitingCategory (until one is set on the job)
        else bad
            W->>S: row = Bad (+ reason)
        end
    end
    W->>S: all Copied → Finished · Bad and retries left → Queued (bad tracks only) · else Failed
```

### Affected Projects
| Project | Role |
|---|---|
| `Sannel.Encoding.Manager.Data` | New `EncodeOutputFile` entity (`Features/Verification/Entities`); `EncodeQueueItem.RetryTrackIndexesJson` / `VerifyAttempt` / `LibraryCategory`; `AppSettings.LibraryRoots`, `TracksFolder` and the four category folder names. |
| `Sannel.Encoding.Manager.Migrations.Sqlite` / `.Postgres` | `AddOutputVerification` migration in **both** providers. |
| `Sannel.Encoding.Manager.Web` | New `Features/Verification` slice; runner API endpoint; "Verifying" status; Settings, Queue page and detail dialog; MCP. |
| `Sannel.Encoding.Runner` | Reports each output file and its expected length; encodes only `OnlyTrackIndexes` on a retry. |

### Feature Folder Structure
```
src/Sannel.Encoding.Manager.Web/Features/Verification/
├── Options/VerificationOptions.cs            # config section "Verification"
├── Dto/                                      # OutputCheckResult and LibraryDestinationResult unions, ReportedOutput
├── Services/
│   ├── IOutputFileVerifier.cs, OutputFileVerifier.cs         # ffmpeg: length, then error scan
│   ├── ILibraryCategoryDetector.cs, LibraryCategoryDetector.cs       # TVDB / OMDb → Anime, AnimeMovies, Shows, Movies
│   ├── ILibraryDestinationResolver.cs, LibraryDestinationResolver.cs # category folder + drive choice
│   ├── IFreeSpaceProvider.cs, FreeSpaceProvider.cs           # free space of a root
│   ├── IOutputFileMover.cs, OutputFileMover.cs               # copy → size check → rename → delete source
│   └── IOutputVerificationService.cs, OutputVerificationService.cs  # the queue and job settlement
└── BackgroundServices/OutputVerificationWorker.cs            # single consumer
```

### Key decisions
- **The queue is the table.** `EncodeOutputFile` rows with status `Pending` are the queue (oldest `CreatedAt` first),
  so it survives restarts; at startup rows left `Verifying` go back to `Pending` and rows left `Copying` to
  `Verified` (the scan is not repeated).
- **Job states.** The runner's "Finished" becomes `Verifying` when the job has output rows. The worker settles a
  `Verifying` job once none of its rows is pending: `Finished`, `Queued` again (with `RetryTrackIndexesJson` and
  `VerifyAttempt + 1`), or `Failed` with `LastError` listing each bad file.
- **Category per job, detected late.** `EncodeQueueItem.LibraryCategory` is filled when the job's first verified
  file is ready to move: TVDB genres / original language for series, OMDb genre / country / language for movies.
  No id, no match or a service error gives no category: the file becomes `AwaitingCategory`, the job stays
  `Verifying` with a message, and `SetCategoryAsync` (job dialog, MCP `set_library_category`) puts the files back in
  the queue as `Verified`, so they are moved without a second scan. Nothing is ever filed under a guess.
- **Destination.** `<root>/<category folder>/<path below the tracks folder>`; a leading category folder name in the
  template is dropped. The root is the one that already has the title in that category — a folder with the
  same `[tvdbid-…]` / `[imdbid-…]` tag (its existing name is kept), else one with the same name — else the one with
  the most free space; roots without room are skipped; no usable root is `CopyFailed`.
- **Hold.** `EncodeQueueItem.HoldOutputs` keeps a job's verified files in the output root: the row becomes `Held`
  (settled, counted as good) and the job finishes. `SetHoldAsync(false)` puts `Held` rows back as `Verified` and the
  job back to `Verifying`, so they are moved without a second scan.
- **Retry only the bad tracks.** The claim response carries `OnlyTrackIndexes`; the runner still receives every track
  (output paths depend on the whole list) and skips the others. Re-reporting a file resets its row to `Pending`.
- **A failed move is not a bad encode.** `CopyFailed` fails the job without re-encoding (full disk, permissions).
- **ffmpeg missing is not a verdict.** The file stays `Pending`; nothing is moved unchecked or marked bad.
- **The server decides the expected length.** `ISourceLengthService` measures the source when the file is verified:
  ffmpeg on the source media file, or the stored HandBrake scan (`DiscScanCache`, whatever its age) for a disc title
  or chapter range. When it cannot measure the source, a disc title is verified with no source length (errors, and decoded
  length against the file's own header) and a media file falls back to the length the runner reported.
- **Two length checks.** The header length is checked first (cheap). The error scan also reports how much decoded
  (`-progress`), which catches a truncated Matroska file whose header still holds the full length.
- **Known harmless ffmpeg output.** `Error parsing Opus packet header` is printed for every good Opus-in-Matroska
  file (HandBrake's included) and is ignored; `Verification:IgnoredErrors` adds more.
- **Compatibility.** An old runner never reports outputs, so its jobs finish as before. An old server answers the new
  endpoint with 404; the runner logs it and carries on.

### Verification
Unit tests cover the verifier (mocked and real ffmpeg), the mover, the queue service (ordering, settle, retry, limits,
feature off, category folders, drive choice, waiting for a category), the category and path rules and the runner's expected-length helper. See `docs/docs/configuration/output-verification.md` for the
user-facing behaviour.
