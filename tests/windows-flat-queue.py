from pathlib import Path
root=Path('Windows-Source/mac-native/CinecoreMac')
main=(root/'MainWindow.cs').read_text()
queue=main.split('private async void ShowPlaybackQueue',1)[1].split('private void OpenSettings',1)[0]
assert 'QueueRows(' not in queue, 'Playback queue still uses recursive number groups'
assert 'known.Count <= 1 && _videoQueue.Count == 0' in queue, 'single local file should use folder fallback'
assert '_playbackQueuePanel.Open' in queue
v=(root/'PlaybackQueuePanel.cs').read_text()
assert 'new ListBox' in v and 'ScrollIntoView' in v and 'IsCurrent' in v
assert 'Key.Escape' in v and 'TextChanged' in v
print('Flat queue wiring, current-item scroll, and local fallback checks passed.')
