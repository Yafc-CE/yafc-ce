#!/usr/bin/env python3
"""Fail when a text file in git contains characters that are invisible or can hide code.

Visible non-ASCII text (translations, symbols like ≥ or μ) is fine. What is reported:
- private use characters (PUA) and unassigned code points
- format characters: zero-width characters, text direction controls ("Trojan Source"), tag characters
- variation selectors (used to hide data in the "GlassWorm" attacks)
- control characters other than tab, line feed and carriage return
- line and paragraph separators, and letters or symbols that look like nothing at all
- a byte order mark anywhere except at the start of a file
- files that are not valid UTF-8

Only files with a known binary extension are skipped. A NUL byte in any other file is reported
too, because a NUL in a comment doesn't stop the C# compiler and the file must still be checked.
A new kind of binary file fails the check until its extension is added to BINARY_EXTENSIONS.
"""

import os
import subprocess
import sys
import unicodedata

# Images, fonts and native libraries.
BINARY_EXTENSIONS = {".a", ".dll", ".dylib", ".gif", ".ico", ".png", ".so", ".ttf"}

ALLOWED_CONTROLS = {"\t", "\n", "\r"}
BOM = "\N{ZERO WIDTH NO-BREAK SPACE}"

# Letters and symbols that are drawn as an empty space.
BLANK_LOOKING = {
    0x115F,  # HANGUL CHOSEONG FILLER
    0x1160,  # HANGUL JUNGSEONG FILLER
    0x2800,  # BRAILLE PATTERN BLANK
    0x3164,  # HANGUL FILLER
    0xFFA0,  # HALFWIDTH HANGUL FILLER
}


def is_variation_selector(code: int) -> bool:
    return 0xFE00 <= code <= 0xFE0F or 0xE0100 <= code <= 0xE01EF


def is_hidden(char: str, index: int) -> bool:
    if char == BOM:
        return index != 0
    if char.isascii():
        return (char < " " or char == "\x7f") and char not in ALLOWED_CONTROLS

    code = ord(char)
    category = unicodedata.category(char)
    return (
        category in ("Cc", "Cf", "Co", "Cn", "Cs", "Zl", "Zp")
        or is_variation_selector(code)
        or code in BLANK_LOOKING
    )


# Names for characters that have no name of their own.
CATEGORY_NAMES = {
    "Cc": "control character",
    "Cn": "unassigned code point",
    "Co": "private use character",
    "Cs": "surrogate",
}


def describe(char: str) -> str:
    category = unicodedata.category(char)
    name = unicodedata.name(char, CATEGORY_NAMES.get(category, category))
    return f"U+{ord(char):04X} {name}"


def check_file(path: str) -> list[tuple[int, int, str]]:
    """Returns (line, column, message) for each problem in the file."""
    with open(path, "rb") as file:
        return check_data(file.read())


def check_data(data: bytes) -> list[tuple[int, int, str]]:
    """Returns (line, column, message) for each problem in the file contents."""
    try:
        text = data.decode("utf-8")
    except UnicodeDecodeError as error:
        line = data[: error.start].count(b"\n") + 1
        return [(line, 1, f"not valid UTF-8 ({error.reason})")]

    problems = []
    line, column = 1, 1
    for index, char in enumerate(text):
        if is_hidden(char, index):
            problems.append((line, column, describe(char)))
        if char == "\n":
            line, column = line + 1, 1
        else:
            column += 1
    return problems


def main() -> int:
    files = subprocess.run(["git", "ls-files", "-z"], check=True, capture_output=True).stdout
    found = 0
    for path in files.decode("utf-8").split("\0"):
        if not path or os.path.splitext(path)[1].lower() in BINARY_EXTENSIONS:
            continue
        for line, column, message in check_file(path):
            # Shown as an annotation on the pull request.
            print(f"::error file={path},line={line},col={column}::Hidden character: {message}")
            found += 1

    if found:
        print(f"Found {found} hidden or unexpected character(s), see above.", file=sys.stderr)
        return 1
    print("No hidden characters found.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
