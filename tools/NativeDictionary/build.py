# SPDX-License-Identifier: GPL-3.0-or-later
# Dictionary inputs pinned by meltype/Meltype 4ddbcdcc5.
import bz2
import hashlib
import pathlib
import shutil
import subprocess
import urllib.request

root = pathlib.Path(__file__).resolve().parents[2]
pins = root / "native/mozc"
cache = root / "experimental-build/dictionary"
commit = (pins / "MOZC_COMMIT").read_text().strip()
mozc = cache / commit
ut = cache / "ut"
ut.mkdir(parents=True, exist_ok=True)
mozc.mkdir(exist_ok=True)


def git(*args):
    subprocess.run(["git", "-C", mozc, *args], check=True)


if not (mozc / ".git").exists():
    git("init")
git("sparse-checkout", "set", "src/data")
if not (mozc / "src/data/dictionary_oss").is_dir():
    git("fetch", "--depth", "1", "https://github.com/google/mozc.git", commit)
git("checkout", "--detach", commit)

for row in (pins / "UT_DICTIONARIES").read_text(encoding="utf-8").splitlines():
    if not row or row.startswith("#"):
        continue
    name, revision, digest = row.split("\t")
    repo = f"mozcdic-ut-{name}"
    archive = ut / f"{repo}.txt.bz2"
    if not archive.exists() or hashlib.sha256(archive.read_bytes()).hexdigest() != digest:
        urllib.request.urlretrieve(f"https://raw.githubusercontent.com/utuhiro78/{repo}/{revision}/{archive.name}", archive)
    if hashlib.sha256(archive.read_bytes()).hexdigest() != digest:
        raise ValueError(f"SHA-256 mismatch: {repo}")
    with bz2.open(archive) as src, archive.with_suffix("").open("wb") as dest:
        shutil.copyfileobj(src, dest)

out = root / "native/dictionary/meltype.dic"
out.parent.mkdir(exist_ok=True)
temp = cache / "meltype.dic"
subprocess.run(["dotnet", "run", "--project", root / "tools/NativeDictionary", "-c", "Release", "--",
                mozc / "src/data", root / "dictionaries", temp, ut], check=True)
temp.replace(out)
