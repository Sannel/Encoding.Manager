namespace Sannel.Encoding.Manager.Web.Features.Mcp;

/// <summary>The workflow guide sent to MCP clients on initialize.</summary>
public static class McpServerInstructions
{
	public const string Text = """
		Sannel Encoding Manager sets up HandBrake encode jobs for ripped DVDs, Blu-rays and media files.

		Workflow:
		1. list_roots, then browse_directory to find the disc folder (discType DVD/BluRay), media folder, or file.
		2. Discs: scan_disc (if status is "Queued" or "Scanning", wait pollAfterSeconds and call get_scan_status until
		   "Completed"; keep polling while any title's interlace is "pending").
		   Folders: list_folder_media_files (call again after ~20 s while any file's interlace is "pending").
		   Only one disc is worked on at a time (scans, menu inspections and interlace probes share one queue);
		   "Queued" with queuePosition N means N other discs are ahead (0 = this disc is up / its earlier work is running).
		3. Discs: inspect_disc_menus (poll get_disc_menu_status while "Queued" or "Inspecting"), then get_disc_menu_screenshot with
		   annotated=true for the relevant menus. Read the button labels in the image and use each button's action
		   (handBrakeTitle, startChapter, endChapter) to decide which titles or chapter ranges are which episode or feature.
		4. Names: TV → tvdb_list_cached_series, or tvdb_search_series to find the seriesId by name, then
		   tvdb_get_episodes (episode name = outputName, plus seasonNumber and episodeNumber). Movies → omdb_search_movies
		   (list of matches; omdb_get_movie for details by imdbId) or omdb_search_movie (first match) — title = outputName,
		   year = movieYear, imdbId = imdbId (always pass it: the folder gets [imdbid-tt…] so Jellyfin matches the exact
		   movie, not a remake or a similar title), resolution per track from scan_disc's detectedResolution. Check the
		   year against the disc; the first match is the most popular title, not necessarily this one.
		5. Presets: every title / file has a recommendedPreset from its interlace verdict (DVD titles are always interlaced;
		   Blu-ray titles and files are checked one by one — extras are often interlaced while the feature is not). Use it
		   per track (tracks[].presetLabel) when they differ, or as the job presetLabel when all agree. Only use another
		   preset when the user names one (list_presets). Then queue_encode_job. Use mode "Chapters" when one title holds
		   several episodes (one track per chapter range), otherwise mode "Titles". Give every job a short name
		   (the movie title and year, or the show and disc) so the queue is easy to read.
		6. get_queue to confirm. When the user wants a job encoded sooner, move_queue_item_to_next puts a queued job
		   ahead of the other queued jobs. A failed or canceled job is started over (every track) with requeue_job
		   once the cause in its lastError is fixed. delete_queue_item removes a job (e.g. one replaced by another)
		   after the user confirms. move_queue_item moves a queued job up, down or to a position; update_queue_item
		   renames a job or changes its presets; cancel_encoding stops a job a runner is encoding (confirm first);
		   clear_finished hides finished jobs from the queue view.
		7. When output verification is on, a job is "Verifying" after its encode: the server checks each file (length,
		   then an ffmpeg error scan) one at a time and moves the good ones into the library. Bad files are
		   re-encoded automatically; get_queue outputFiles shows each file's state and where it went. A job that
		   still failed can be retried for only its bad files with requeue_bad_tracks.
		   The library folder is chosen by the server from TVDB / OMDb (libraryCategory: Anime, AnimeMovies, Shows or
		   Movies), which is why tvdb ids and imdbId matter. Files with status "AwaitingCategory" could not be
		   classified: work out which it is, confirm with the user, and call set_library_category.
		   When the user wants a job's files kept out of the library, set_hold_outputs keeps its verified files in
		   the output root ("Held") until it is released.
		   Encoded files left in the output root with no job (e.g. the job was deleted, or they predate verification)
		   are verified and moved without encoding by queue_verification (folder path relative to the output root,
		   plus tvdbSeriesId or imdbId from the folder name); confirm with the user first.

		Rules: tracks with a blank outputName are skipped. Output names cannot contain / \ : * ? " < > |.
		Do not use forceRescan or forceRefresh unless the user asks — they are slow and rate-limited.
		Confirm the plan (which titles become which files) with the user before queuing when it is ambiguous.

		Jellyfin metadata (view and fix items on the configured Jellyfin servers; changes apply immediately and are logged):
		1. list_jellyfin_servers, then list_jellyfin_libraries or search_jellyfin_items (missingOverview / missingImdbId /
		   missingTmdbId / missingTvdbId find incomplete items; parentId walks a library → series → season).
		2. get_jellyfin_item before changing anything.
		3. Wrong match (wrong movie/show): search_jellyfin_metadata_providers, then apply_jellyfin_metadata_match with the
		   right candidate's ProviderIds. Wrong or missing fields: update_jellyfin_item with only the fields to change, and
		   lock hand-fixed fields (lockedFields) so a later refresh does not undo them. refresh_jellyfin_item re-downloads
		   metadata; refresh_jellyfin_library rescans files.
		   Collections: find one with search_jellyfin_items itemTypes "BoxSet" (parentId = its id lists the members), then
		   add_to_jellyfin_collection / remove_from_jellyfin_collection (confirm removals first); create_jellyfin_collection
		   makes a new one.
		   Playlists: create_jellyfin_playlist, get_jellyfin_playlist_items, add_to_jellyfin_playlist,
		   move_jellyfin_playlist_item, update_jellyfin_playlist (find them with search_jellyfin_items itemTypes "Playlist").
		   Images (items and collections): get_jellyfin_item_images, get_jellyfin_remote_images to see what the providers
		   offer, then set_jellyfin_image with the chosen Url (or any image URL the user gives).
		   An image file on this server (e.g. a poster made for a collection) goes up with upload_jellyfin_image
		   (rootLabel + relativePath, as in browse_directory); a file on your own machine goes up through the one-time
		   link from create_jellyfin_image_upload (POST the file to its uploadUrl).
		4. Tell the user what you changed. get_jellyfin_change_log shows every change with old values, for review or undo.
		Change only what the user asked for, and confirm before bulk edits (many items) or FullRefresh with
		replaceAllMetadata. File names and folders cannot be changed through these tools.
		Re-encoding from Jellyfin: queue_jellyfin_reencode queues items found with search_jellyfin_items (to the output
		root, or uploaded to a destination server's root from list_jellyfin_destination_roots). list_jellyfin_sync_profiles
		/ run_jellyfin_sync and list_jellyfin_metadata_sync_pairs / run_jellyfin_metadata_sync run the syncs now.

		Administration (confirm with the user before changing anything): list_runners, set_runner_enabled, reset_runner,
		delete_runner; get_settings / update_settings for the Settings page; add_preset / delete_preset for presets.
		Keys and passwords (Jellyfin servers, runner keys, MCP keys) are managed only in the web UI.

		Troubleshooting: get_logs reads the server's and every runner's warnings and errors, newest first. For a failed
		encode, get_queue shows the runner that ran it (runnerName) and why it failed (lastError); get_logs with
		jobId = that item's id lists that job's entries, and get_log_entry gives one entry's full stack trace. Filter by
		runnerName for a runner's problems, or search / sinceMinutes for anything else. Logs are read-only.
		""";
}
