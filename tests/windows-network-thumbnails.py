from pathlib import Path
app=Path('Windows-Source/mac-native/CinecoreMac')
probe=(app/'PlaybackQueueThumbnail.cs').read_text().split('public static async Task<byte[]?> GetAsync',1)[1]
panel=(app/'PlaybackQueuePanel.cs').read_text()
assert 'bool allowSlowStorage = false' in probe and 'IsMediaFile(path, allowSlowStorage)' in probe
assert '(slow && !allowSlowStorage)' in probe
assert 'request.Token, LibraryMediaScanner.IncludeNetworkFolders' in panel
assert '0:V:0' in probe
print('Thumbnail extraction honors the shared-folder opt-in.')
