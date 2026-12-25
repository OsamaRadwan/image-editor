"""Inputs for disposable APT tests. Both root layers are official linux/amd64 images."""
from pathlib import Path
import hashlib
import json
import re

# Pinned official Ubuntu 24.04 and Debian trixie-slim container root filesystems.
ROOTS = {
    "ubuntu": "973cd1c1109b3f09e66de7df94ff94586a69c1363c6fa3ceee2dc99f975cdd55",
    "debian": "95e67d9a68c49a4851abf3fb57c4ce47e2062edebb16dd0a4bd711b40f37a13b",
}


def checked(path, digest):
    data = path.read_bytes()
    if hashlib.sha256(data).hexdigest() != digest:
        raise ValueError("Invalid digest for " + path.name)
    return data


def dependencies(build, system, session):
    log = build / "quality" / f"{system}-{session}-4096-deb-plan.log"
    text = log.read_text("utf-8", errors="replace")
    names = re.findall(r"^DEPENDENCY ([a-z0-9][a-z0-9+.-]*)$", text, re.M)
    if "GUEST-EXIT=0" not in text or "PLAN COMPLETE" not in text or "image-editor" not in names:
        raise ValueError("Collect the deb-plan guest first")
    return sorted(set(names) - {"image-editor"})


def payload_manifest():
    """Generate independent file checksums from the original published Linux archive."""
    import tarfile
    repo = Path(__file__).resolve().parents[2]
    name = "ImageEditor-1.0.0-linux-x64.tar.gz"
    path = repo / "dist" / name
    with path.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    if f"{digest}  {name}" not in (repo / "docs/SHA256SUMS.txt").read_text().splitlines():
        raise ValueError("Wrong original Linux release")
    rows = []
    with tarfile.open(path, mode="r:gz") as tar:
        for member in tar:
            name = member.name.removeprefix("ImageEditor/")
            if not member.isfile() or name == member.name or ".." in Path(name).parts:
                raise ValueError("Invalid release member")
            checksum = hashlib.file_digest(tar.extractfile(member), "sha256").hexdigest()
            rows.append(f"{checksum}  {name}\n")
    return "".join(rows).encode()


def append_files(add, build, cache, system, distribution, run, session):
    installer = "image-editor_1.0.0_amd64.deb"
    sums = (distribution / "SHA256SUMS.txt").read_text("utf8").splitlines()
    [digest] = [s.split("  ")[0] for s in sums if s.endswith("  " + installer)]
    add("qa/deb-sha", data=(digest + "\n").encode())
    add("target/tmp/" + installer, data=checked(distribution / installer, digest))
    add("qa/rootfs.tar.gz", data=checked(build / "os" / (system + ".tar.gz"), ROOTS[system]))
    release = (cache / "Release").read_text("utf8")
    sections = ["main"] if system == "debian" else ["main", "universe"]
    sources = []
    for section in sections:
        page = f"{section}/binary-amd64/Packages.xz"
        match = re.search(r"^ ([0-9a-f]{64})\s+\d+\s+" + re.escape(page) + "$", release, re.M)
        if not match:
            raise ValueError("Missing index checksum for " + page)
        path = cache / ("Packages.xz" if system == "debian" else page.replace("/", "-"))
        add(f"target/mirror/{section}/Packages.xz", data=checked(path, match[1]))
        sources.append(f"deb [trusted=yes] file:/mirror/{section} ./\n")
    # The guest has no network or host mounts. Only the pinned local files are available.
    add("target/offline.list", data="".join(sources).encode())
    if run == "deb":
        add("target/qa/payload.sha256", data=payload_manifest())
        packages = json.loads((cache / "packages.json").read_bytes())
        for name in dependencies(build, system, session):
            record = packages[name]
            source = cache / (name + ".deb")
            if not source.exists():
                source = build / "deps" / system / (name + ".deb")
            add("target/mirror/main/" + package_path(record), data=checked(source, record["SHA256"]))
        if len(sections) > 1:
            add("target/mirror/universe/pool", 0o120777, b"../main/pool")


def fetch_root(build, system):
    """Download one pinned public root layer. Do not forward registry auth to a CDN."""
    import urllib.request
    dest = build / "os" / (system + ".tar.gz")
    dest.parent.mkdir(parents=True, exist_ok=True)
    digest = ROOTS[system]
    if not dest.exists():
        scope = f"repository:library/{system}:pull"
        auth = "https://auth.docker.io/token?service=registry.docker.io&scope=" + scope
        with urllib.request.urlopen(auth, timeout=45) as response:
            token = json.load(response)["token"]
        url = f"https://registry-1.docker.io/v2/library/{system}/blobs/sha256:{digest}"
        request = urllib.request.Request(url)
        request.add_unredirected_header("Authorization", "Bearer " + token)
        with urllib.request.urlopen(request, timeout=160) as response:
            data = response.read(40 * 1024 * 1024)
        if hashlib.sha256(data).hexdigest() != digest:
            raise ValueError("Unexpected root filesystem")
        with dest.open("xb") as out:
            out.write(data)
    checked(dest, digest)
    print("Verified base", system, digest)


def package_path(record):
    path = record["Filename"]
    if not re.fullmatch(r"pool/[a-zA-Z0-9_.+~%/-]+\.deb", path) or ".." in path.split("/"):
        raise ValueError("Unexpected distribution filename")
    return path


def fetch_packages(build, cache, system, session):
    import urllib.request
    from concurrent.futures import ThreadPoolExecutor
    base = "https://deb.debian.org/debian/" if system == "debian" else "https://archive.ubuntu.com/ubuntu/"
    packages = json.loads((cache / "packages.json").read_bytes())
    folder = build / "deps" / system
    folder.mkdir(parents=True, exist_ok=True)
    names = dependencies(build, system, session)

    def fetch(name):
        record = packages[name]
        filename = package_path(record)
        src = cache / (name + ".deb")
        if not src.exists():
            src = folder / (name + ".deb")
        if not src.exists():
            with urllib.request.urlopen(base + filename, timeout=150) as response:
                data = response.read(int(record["Size"]) + 1)
            if len(data) != int(record["Size"]) or hashlib.sha256(data).hexdigest() != record["SHA256"]:
                raise ValueError("Invalid distribution package " + name)
            with src.open("xb") as out:
                out.write(data)
        checked(src, record["SHA256"])

    with ThreadPoolExecutor(5) as pool:
        list(pool.map(fetch, names))
    print("Verified", system, session, len(names), "APT dependencies")


if __name__ == "__main__":
    import argparse
    import os
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("system", choices=ROOTS)
    goal = parser.add_mutually_exclusive_group(required=True)
    goal.add_argument("--fetch-root", action="store_true")
    goal.add_argument("--fetch-packages", choices=["x11", "xwayland"])
    args = parser.parse_args()
    build = Path(os.environ["IE_BUILD"])
    if args.fetch_root:
        fetch_root(build, args.system)
    else:
        cache = Path(os.environ.get("IE_GUEST_CACHE", os.environ["IE_TEST_EXCHANGE"]))
        if args.system == "ubuntu":
            cache /= "ubuntu"
        fetch_packages(build, cache, args.system, args.fetch_packages)
