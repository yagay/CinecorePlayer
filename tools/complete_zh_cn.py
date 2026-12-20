#!/usr/bin/env python3
"""Fill missing zh-CN cells in Cinecore's existing four-column TSV.

Preserves all existing translations, source columns, and format tokens.
Run: python tools/complete_zh_cn.py
"""
from __future__ import annotations
import os
import re
import time
from pathlib import Path
from deep_translator import GoogleTranslator

ROOT = Path(__file__).resolve().parents[1]
TSV = ROOT / "Windows-Source/mac-native/CinecoreMac/Lang/strings.tsv"
# Protect C# string-format tokens, printf-style tokens, XML/HTML tags and app names.
PROTECTED = re.compile(r"\{[^{}]+\}|%\d*\$?[sdif]|<[^>]+>|\\[nrt]|https?://\S+|\b(?:Jellyfin|Emby|Cinecore|madVR|MPC-VR|MPV|DLNA|HDR|SDR|Dolby|DTS|CoreAudio|WASAPI|ASIO|OpenSubtitles|Subdl|Trakt|Last\.fm|macOS|Windows|Finder)\b")
TOKENS = re.compile(r"\{[^{}]+\}|%\d*\$?[sdif]")
translator = GoogleTranslator(source="en", target="zh-CN")

def protected_translate(source: str) -> str:
    tokens = []
    def hide(m):
        tokens.append(m.group(0))
        return f"ZXQTOKEN{len(tokens)-1}ZXQ"
    masked = PROTECTED.sub(hide, source)
    result = translator.translate(masked)
    if not result:
        raise ValueError("Empty translation")
    for i, token in enumerate(tokens):
        result = result.replace(f"ZXQTOKEN{i}ZXQ", token)
    if any(f"ZXQTOKEN{i}ZXQ" in result for i in range(len(tokens))):
        raise ValueError("Unresolved protected token")
    if sorted(TOKENS.findall(source)) != sorted(TOKENS.findall(result)):
        raise ValueError("Format placeholder mismatch")
    if "\t" in result or "\n" in result:
        raise ValueError("Unexpected TSV control character")
    return result

def main():
    rows = TSV.read_text(encoding="utf-8-sig").splitlines(keepends=True)
    pending = []
    for i, row in enumerate(rows):
        fields = row.rstrip("\r\n").split("\t")
        if len(fields) >= 4 and fields[1].strip() and not fields[3].strip():
            pending.append((i, fields))
    print(f"Missing translations: {len(pending)}", flush=True)
    failures = []
    for number, (idx, fields) in enumerate(pending, 1):
        english = fields[1]
        for attempt in range(5):
            try:
                zh = protected_translate(english)
                if zh == english and re.search(r"[A-Za-z]{3,}", english) and not PROTECTED.fullmatch(english):
                    raise ValueError("Untranslated English")
                fields[3] = zh
                ending = "\r\n" if rows[idx].endswith("\r\n") else "\n" if rows[idx].endswith("\n") else ""
                rows[idx] = "\t".join(fields) + ending
                break
            except Exception as exc:
                if attempt == 4:
                    failures.append((idx + 1, english, str(exc)))
                else:
                    time.sleep(min(2 ** attempt, 12))
        if number % 50 == 0:
            TSV.write_text("".join(rows), encoding="utf-8")
            print(f"Processed {number}/{len(pending)}; failed {len(failures)}", flush=True)
        time.sleep(0.1)
    TSV.write_text("".join(rows), encoding="utf-8")
    if failures:
        print("Untranslated rows:", failures[:30], flush=True)
        raise SystemExit(f"{len(failures)} rows still require translation")
    print(f"Completed {len(pending)} missing entries", flush=True)

if __name__ == "__main__":
    main()
