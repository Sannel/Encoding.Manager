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
		   ahead of the other queued jobs.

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
		4. Tell the user what you changed. get_jellyfin_change_log shows every change with old values, for review or undo.
		Change only what the user asked for, and confirm before bulk edits (many items) or FullRefresh with
		replaceAllMetadata. File names and folders cannot be changed through these tools.

		Troubleshooting: get_logs reads the server's and every runner's warnings and errors, newest first. For a failed
		encode, get_queue shows the runner that ran it (runnerName) and why it failed (lastError); get_logs with
		jobId = that item's id lists that job's entries, and get_log_entry gives one entry's full stack trace. Filter by
		runnerName for a runner's problems, or search / sinceMinutes for anything else. Logs are read-only.
		""";
}
