"""Build the shared RU/EN index from FrequencyWords, CC BY-SA 4.0. Run with Python 3."""
from pathlib import Path
import hashlib
import gzip
import re
import urllib.request

root = Path(__file__).resolve().parents[1]
cache = root / ".build"
cache.mkdir(exist_ok=True)
revision = "525f9b560de45753a5ea01069454e72e9aa541c6"
checksums = {
    "en": "7fea67ab954e2c01df6c608c9826e594cf36f8823b3243554f88245fb75dc506",
    "ru": "32dfd94138aea2667ec455dcc8512029e39bd4b8ea70b09410d569b69d511a30",
}
en, ru, seed = (root / "models/layout.txt").read_text("utf-8").splitlines()
swap = str.maketrans(en + ru, ru + en)
words = {}
for lang, expected in checksums.items():
    source = cache / (lang + ".words")
    if not source.exists():
        url = f"https://raw.githubusercontent.com/hermitdave/FrequencyWords/{revision}/content/2018/{lang}/{lang}_full.txt"
        urllib.request.urlretrieve(url, source)
    if hashlib.sha256(source.read_bytes()).hexdigest() != expected:
        raise ValueError(f"Unexpected input for {lang}")
    pattern = re.compile(r"[a-z]{3,36}" if lang == "en" else r"[а-яё]{3,36}")
    rank = 0
    with source.open(encoding="utf-8") as f:
        for row in f:
            word = row.split(" ", 1)[0]
            if not pattern.fullmatch(word) or word in words:
                continue
            rank += 1
            words[word] = rank
            if rank == 150000:
                break
    assert rank == 150000
for word in seed.split():
    words[word] = 0

# Never convert an established source word. During typing protect even partial
# matches in the current language. Keep short and low-frequency guesses conservative.
prefixes = {w[:n] for w in words for n in range(4, min(len(w), 8)+1)}
early = set()
for word, rank in words.items():
    if rank > 40000:
        continue
    for n in range(4 if rank < 5000 else 5, min(len(word), 8)+1):
        prefix = word[:n]
        source = prefix.translate(swap)
        if source.isalpha() and source not in prefixes:
            early.add(prefix)

# Records are keyed by the desired word, not by the mistyped characters.
# A single byte encodes membership, conversion after space and live matching.
with gzip.GzipFile(root / "models/layout.lex.gz", "wb", mtime=0) as db:
    counts = [0, 0, 0]
    for word in sorted(words.keys() | early):
        rank = words.get(word, 999999)
        after = (rank <= 150000 and (len(word) >= 5 or rank <= (10000 if len(word) == 4 else 1000))
                 and word.translate(swap) not in words)
        bits = int(word in words) + 2 * int(after) + 4 * int(word in early)
        db.write(f"{word}{bits}\n".encode("utf-8"))
        for i in range(3):
            counts[i] += (bits >> i) & 1
print("Words, after-space candidates, live prefixes:", *counts)
