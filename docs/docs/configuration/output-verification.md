# Output Verification

When **Library Roots** are chosen on the Settings page, the server checks every file a runner encodes and then files
it in your library — anime in the anime folders, shows in the shows folder, movies in the movies folder:

1. The runner encodes into the **Output Root** (the "tracks" folder), as before, and tells the server about each file.
2. The server checks the file, **one file at a time**:
   - **Length** — read from the file's header with ffmpeg and compared with the length of the source, which the
     **server measures itself**: for a media file it reads the source file's length with ffmpeg; for a disc title or
     chapter range it uses its own scan of the disc (the one made when the job was set up). When the server cannot
     measure the source: a **DVD / Blu-ray** title is verified without a source length (the runner's figure is not
     used), and a media file falls back to the length the runner reported. A file that is too short or too long is
     bad; the error scan is skipped.
   - **Errors** — ffmpeg decodes every video and audio stream. Any error it reports makes the file bad. The amount
     that actually decoded is compared with the expected length too (or, when there is no source length, with the
     length in the file's own header), because a truncated Matroska file can still carry
     its full length in the header.
3. A good file is copied into its library folder (see [Where a file goes](#where-a-file-goes)), the copy's size is
   checked, and the original is deleted from the Output Root (folders left empty are removed).
4. A bad file stays in the Output Root and its track is **encoded again** — only the bad tracks, not the whole job.
   After `Verification:MaxRetries` re-encodes the job fails and lists each bad file with the reason.

While the server works through a job's files the job shows **Verifying** in the queue. Open the job to see each file's
state (waiting, verifying, moving, verified, bad), its expected and actual length, where it was moved to, and why a
file was rejected. A failed job has a **Re-encode bad files only** button there; the queue's reset button encodes
every track again.

Choose no Library Roots to turn verification off: files stay in the Output Root, unchecked.

## Where a file goes

A verified file is moved to `<library root>/<category folder>/<its path below the tracks folder>`. For example, with
Output Root `Q`, tracks folder `tracks` and library roots `G` and `H`:

| Encoded to | Moved to |
|---|---|
| `Q/tracks/Monk [tvdbid-78490]/Season 01/…mkv` | `G/Shows/Monk [tvdbid-78490]/Season 01/…mkv` |
| `Q/tracks/Dragon Ball [tvdbid-76666]/Season 01/…mkv` | `H/Anime/Dragon Ball [tvdbid-76666]/Season 01/…mkv` |
| `Q/tracks/The Wind Rises (2014)/…mkv` | `G/Anime Movies/The Wind Rises (2014)/…mkv` |
| `Q/tracks/Elf (2003)/…mkv` | `H/Movies/Elf (2003)/…mkv` |

**The category** is decided by the server, once per job, when its first file is ready to move:

| Job | Category | Rule |
|---|---|---|
| TV (has a TVDB id) | **Anime** | TVDB lists the genre "Anime", or "Animation" with Japanese as original language or country |
| TV (has a TVDB id) | **Shows** | everything else |
| Movie (has an IMDb id) | **Anime Movies** | OMDb lists the genre "Animation" and the first country is Japan or the first language is Japanese |
| Movie (has an IMDb id) | **Movies** | everything else |

A file only ever goes into the folder of its job's category. When the server cannot tell — the job has no TVDB or
IMDb id, the title was not found, or TVDB / OMDb could not be reached — the files are still verified but **stay in
the Output Root**, and the job stays **Verifying** with a note that it needs a library folder. Open the job, choose
the **Library folder**, and its files are moved (they are not scanned again). The same select corrects a wrong
detection for files not moved yet; files already moved are not moved again.

Other folders on the library roots (for example a hand-kept `Star Trek` folder) are never written to.

### Keeping a job's files out of the library

Open a job and turn on **Keep verified files in the output root** (MCP: `set_hold_outputs`) to stop its files from
being moved. They are still verified, and bad ones are still encoded again; good ones are marked **Verified, kept in
output root** and the job finishes with the files where the runner wrote them. The switch can be set at any time,
including while the job is still queued. Turn it off to have the kept files moved into the library — they are not
scanned again.

### Verifying files that have no job

Encodes left in the Output Root without a job — the job was deleted, or they were made before verification was
turned on — can be verified and moved without encoding them again with the MCP tool `queue_verification`. Give it a
folder or file relative to the Output Root (e.g. `tracks/Dig (2026) [tvdbid-463422]`) and the TVDB or IMDb id (or the
library category). It creates a verify-only job (mode **Import**) with one file per media file in the folder. Each
file gets the error scan — there is no source to compare its length with — and good ones are moved like any encode's.
Bad files are not encoded again: the job fails and lists them, and **Verify again** checks them once more.

**The drive** is chosen per file. The server first looks in that category folder on every library root for a folder
of the same title:

1. a folder whose name carries the same provider id tag — `[tvdbid-78490]`, `[imdbid-tt0319343]` — whatever the rest
   of the name is, so `Monk (2002) [tvdbid-78490]` is found for `Monk [tvdbid-78490]`. The file goes into **that**
   folder, under its existing name;
2. else a folder with exactly the same name.

When no root has the title, the file goes to the root with the most free space. A root without room for the file is
skipped. If no root has room, or none can be reached, the job fails with that reason and the file stays in the Output
Root; nothing is re-encoded.

If a template starts with a category folder name (the default movie template starts with `Movies/`), that folder is
dropped as well: the category decides the folder, not the template.

## Settings

| Setting | Meaning |
|---|---|
| Output Root | Where runners write. Needed for verification. |
| Library Roots | The drives that hold the library. None = verification off. |
| Tracks Folder | The folder inside the Output Root that the templates write into (e.g. `tracks`). It is left out of the library path. Leave empty if the templates do not use one. |
| Anime / Anime movies / Shows / Movies folder | The category folder names, the same on every library root. Created when missing. |

## Requirements

- The server must mount the Output Root **and every library root**, and it needs **write** access to all of them (it
  deletes verified files from the Output Root). A `:ro` mount of the Output Root on the server will not work. Runners
  only need the Output Root.
- The server should also mount the roots the **sources** are read from (read-only is enough), so it can measure
  their length itself.
- TVDB and OMDb must be configured for automatic categories; without them every job waits for you to choose a folder.
- ffmpeg must be available to the server (it is part of the server container image; see
  [Interlace Detection](interlace-detection.md) for `Interlace:FfmpegPath`). Without ffmpeg, files wait in the queue
  and a warning is logged; nothing is moved unchecked.
- Runners must be updated to the same version as the server. An older runner does not report its files, so its jobs
  finish unverified with the files left in the Output Root.
- Point Jellyfin (or whatever reads your library) at the category folders on the **library roots**, so it only ever
  sees verified files.

Jobs that re-encode a Jellyfin item (downloaded from one server and uploaded to another over SFTP) are not verified.

## Configuration

```json
"Verification": {
  "MaxRetries": 2,
  "DurationToleranceSeconds": 3,
  "DurationTolerancePercent": 1,
  "ScanTimeoutMinutes": 240,
  "PollIntervalSeconds": 15,
  "IgnoredErrors": []
}
```

| Setting | Meaning |
|---|---|
| `MaxRetries` | How many times a job is queued again to re-encode bad files before it fails. |
| `DurationToleranceSeconds` / `DurationTolerancePercent` | A file may differ from the expected length by this many seconds or this percentage of it, whichever is larger. |
| `ScanTimeoutMinutes` | Longest the error scan of one file may run. A scan that does not finish makes the file bad. |
| `PollIntervalSeconds` | How often the server looks for new files when the queue is empty. |
| `IgnoredErrors` | Extra ffmpeg error texts to ignore (matched anywhere in a line). `Error parsing Opus packet header` is always ignored: ffmpeg prints it for every good Opus track in a Matroska file. |

The error scan decodes the whole file, so it takes a while — expect a fraction of the file's running time for 4K AV1,
depending on the server's CPU. Files from all runners share the one queue.

## Troubleshooting

- **A job stays "Verifying".** Check the Logs page for the job: ffmpeg may be missing, or a long scan is still running.
- **A job stays "Verifying" with "Waiting for a library folder".** The server could not classify it. Open the job
  and choose the Library folder (MCP: `set_library_category`).
- **"Could not move the file to …" / "No library root has room".** The file is good but could not be filed (full
  disks, permissions, a drive not mounted). The job fails without re-encoding; fix the cause and use **Re-encode bad
  files only**, or move the file by hand.
- **A title landed in the wrong category.** Move its folder by hand; set the Library folder on the job before its
  remaining files are moved. Later jobs for the title follow the same TVDB / OMDb data, so set their folder too.
- **Good files are reported bad** because of a harmless ffmpeg message: add its text to `Verification:IgnoredErrors`.
- **A file was rejected wrongly, or the cause is fixed.** Open the job and use **Verify again** (MCP:
  `verify_outputs_again`): the rejected files are checked again where they are and nothing is re-encoded. It works on
  a failed job, and on a job still waiting in the queue for its re-encode.
- **Every file has the wrong length.** Raise the tolerance, or check that the preset does not change the length (for
  example a frame-rate conversion that drops the end of the title).
