"""The product's length-preserving TextFolding.ForReading for evaluation inputs."""
import unicodedata


_translations = {c: c - 0xFEE0 for start, end in ((0xFF10, 0xFF19), (0xFF21, 0xFF3A), (0xFF41, 0xFF5A))
                 for c in range(start, end + 1)}
for c in range(0xF900, 0xFB00):
    value = unicodedata.normalize("NFKC", chr(c))
    if len(value) == 1 and ord(value) <= 0xFFFF:
        _translations[c] = value


def for_reading(text):
    return text.translate(_translations)
