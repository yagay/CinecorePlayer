from pathlib import Path
root=Path(__file__).resolve().parents[1]
app=root/'Windows-Source/mac-native/CinecoreMac'
def source(path): return path.read_text()
hud=source(app/'HudView.cs')
main=source(app/'MainWindow.cs')
host=source(app.parent/'VideoHost/Program.cs')
assert '_rcQueue = new Rect(_rcFull.Right +' in hud, 'queue must be after fullscreen'
assert 'EndHoldSpeed' in hud and 'HoldSpeedChanged' in hud, 'hold/release lifecycle not wired'
assert 'case "hold-speed"' in host and 'SetRate(' in host, 'DirectShow should use playback rate, not repeated seeking'
assert 'case "hold-speed"' in source(app/'MpvEngine.cs'), 'MPV speed handling missing'
assert 'var videos = items.Where' in source(app/'LibraryView.Playlists.cs'), 'keep the preceding playlist entries'
assert 'Directory.EnumerateFiles' in main and 'PlayPlaybackListAt' in main, 'local sibling queue fallback missing'
print('Windows playback delta wiring checks passed')
