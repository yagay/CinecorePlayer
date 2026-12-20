from pathlib import Path
root=Path('Windows-Source/mac-native/CinecoreMac')
hud=(root/'HudView.cs').read_text()
main=(root/'MainWindow.cs').read_text()
assert '!_gestureQuiet && !_forcedHide' in hud
assert hud.index('DrawPlaybackFeedback(ctx, size)') < hud.index('float op = Math.Clamp(_opacity')
assert 'if (!_gestureQuiet) _lastMove' in hud
assert 'GestureSeekRequested?.Invoke(value, quiet)' in hud
assert 'if (keepHudHidden) _hud.ShowQuietSeekFeedback' in main
assert 'case Key.Right: SeekTo(_hud.Position + 10, quietSeek)' in main
print('Hidden controls stay hidden on hold, swipe, seek release and keyboard seek.')
