"""Assemble the small, pinned offline payload. Python 3.9+ and Windows curl."""
from concurrent.futures import ThreadPoolExecutor
from hashlib import sha256
from pathlib import Path
import gzip
import io
import os
import subprocess
import tarfile
import zipfile

ROOT = Path(__file__).resolve().parents[1]
WORK = ROOT / ".work"
BUILD = ROOT / "build"
LOCK = ROOT / "tools" / "tex-files.lock"
ARCHIVE = "https://data1b.fullyjustified.net/tlextras-2022.0r0.tar"
INDEX_HASH = "979a52178eb353c803dde1f66efe43ff7ae2ab908000323d4fef29e98e382ebd"
RELEASE = "https://texlive.info/tlnet-archive/2026/03/15/tlnet/archive/"
WINDOWS = {
    "xetex": ("b87901012f4bf0009f8afbb4c95b54d2635bb075c0d7cb223e7dac59b8fdaba1",
              ["xetex.exe", "xetex.dll", "icudt78.dll"]),
    "kpathsea": ("b17e3aaecebc00343d3b5779b6ca191e845e8f6d23e7d70e1bce3b7b2e85c862",
                 ["msvcr100.dll"]),
}


def checksum(data):
    return sha256(data).hexdigest()


def fetch(url, *options):
    return subprocess.check_output(["curl.exe", "--fail", "--silent", "--show-error",
                                    "--location", "--retry", "3", "--max-time", "120",
                                    *options, url])


def pinned(name, url, digest):
    path = WORK / name
    data = path.read_bytes() if path.exists() else fetch(url)
    if checksum(data) != digest:
        raise ValueError("Unexpected SHA-256 for " + url)
    if not path.exists():
        path.write_bytes(data)
    return data


def get_resources(names):
    raw = pinned("index.gz", ARCHIVE + ".index.gz", INDEX_HASH)
    index = {name: (int(start), int(size)) for name, start, size in
             (line.split() for line in gzip.decompress(raw).decode().splitlines())}
    files = WORK / "tex-files"
    files.mkdir(exist_ok=True)
    groups = []
    for name in sorted(names, key=lambda n: index[n]):
        if (files / name).exists():
            continue
        start, size = index[name]
        if not groups or start - groups[-1][1] > 32768 or start - groups[-1][0] > 3000000:
            groups.append([start, start, []])
        groups[-1][1] = start + size
        groups[-1][2].append(name)

    def download(group):
        start, end, subset = group
        data = fetch(ARCHIVE, "--range", f"{start}-{end-1}", "--max-filesize", str(end-start))
        if len(data) != end-start:
            raise ValueError("Incomplete TeX archive range")
        for name in subset:
            offset, size = index[name]
            (files / name).write_bytes(data[offset-start:offset-start+size])

    with ThreadPoolExecutor(5) as pool:
        list(pool.map(download, groups))
    return {name: (files / name).read_bytes() for name in names}


def archive(entries):
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w") as z:
        for name, data in sorted(entries.items()):
            z.writestr(zipfile.ZipInfo(name), data, compress_type=zipfile.ZIP_DEFLATED)
    return buf.getvalue()


def compile_format(entries):
    """Use the exact production engine and data to prepare the XeTeX format."""
    stage = WORK / "xetex-format"
    stage.mkdir(exist_ok=True)
    for name, data in entries.items():
        (stage / name).write_bytes(data)
    (stage / "label-format.tex").write_bytes((ROOT / "tools" / "label-format.tex").read_bytes())
    windows = os.environ["WINDIR"]
    env = dict(SystemRoot=windows, WINDIR=windows, PATH=str(Path(windows) / "System32"),
               TEMP=str(stage), TMP=str(stage), TEXMFCNF=".", HOME=str(stage))
    subprocess.run([str(stage / "xetex.exe"), "-ini", "-etex", "-jobname=labels",
                    "-no-pdf", "-no-shell-escape", "-halt-on-error", "-interaction=nonstopmode",
                    "label-format.tex"], cwd=stage, env=env, check=True, stdout=subprocess.DEVNULL)
    return (stage / "labels.fmt").read_bytes()


def main():
    WORK.mkdir(exist_ok=True)
    BUILD.mkdir(exist_ok=True)
    lock = {name: digest for digest, name in
            (line.split() for line in LOCK.read_text().splitlines())}
    resources = get_resources(lock)
    for name, digest in lock.items():
        if checksum(resources[name]) != digest:
            raise ValueError("Unexpected hash for " + name)

    # TeX Live 2026 Windows packages, revision 77973. Extract only the engine
    # and its three direct dependencies from the verified archives.
    for package, (digest, files) in WINDOWS.items():
        data = pinned(package + "-r77973.tar.xz", RELEASE + package + ".windows.tar.xz", digest)
        with tarfile.open(fileobj=io.BytesIO(data), mode="r:xz") as tar:
            for name in files:
                resources[name] = tar.extractfile("bin/windows/" + name).read()
    resources["language.dat"] = b"english hyphen.tex\n"
    resources["texmf.cnf"] = (ROOT / "tools" / "texmf.cnf").read_bytes()
    resources["labels.fmt"] = compile_format(resources)
    (BUILD / "labels.zip").write_bytes(archive(resources))
    print("Offline payload ready,", len(lock), "pinned TeX files.")


if __name__ == "__main__":
    main()
