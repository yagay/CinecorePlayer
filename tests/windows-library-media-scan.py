from pathlib import Path
root=Path('Windows-Source/mac-native/CinecoreMac')
store=(root/'LibraryStore.cs').read_text()
settings=(root/'SettingsView.cs').read_text()
probe=(root/'PlaybackQueueThumbnail.cs').read_text()
assert 'LocalVideoPathsForMediaScan' in store and 'ApplyScannedMediaInfo' in store
assert 'LibraryMediaScanner.Start(force: true)' in settings
assert 'allowSlowStorage' in probe and 'MacStorage.IsSlowMount(path) && !allowSlowStorage' in probe
assert 'LibraryMediaScanner' in (root/'MainWindow.cs').read_text()
print('Whole local library scan, Windows settings controls, and slow-storage opt-in are wired.')
