import unicodedata

_FULL_WIDTH = {
    c: c - 0xFEE0
    for start, end in ((0xFF10, 0xFF19), (0xFF21, 0xFF3A), (0xFF41, 0xFF5A))
    for c in range(start, end + 1)
}
_COMPAT = {
    c: value
    for c in range(0xF900, 0xFB00)
    if len(value := unicodedata.normalize("NFKC", chr(c))) == 1 and ord(value) <= 0xFFFF
}
_TRANSLATIONS = _FULL_WIDTH | _COMPAT


def for_reading(text):
    return text.translate(_TRANSLATIONS)
