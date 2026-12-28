"""Builds and publishes every plugin that changed since its last release, then updates repo.json.

A plugin is a folder that holds a project file of the same name, such as MyPlugin/MyPlugin.csproj.
"""
import json
import os
import re
import shutil
import subprocess
import time
import zipfile
from pathlib import Path

REPOSITORY = os.environ["GITHUB_REPOSITORY"]
OWNER = os.environ["GITHUB_REPOSITORY_OWNER"]
RUN_NUMBER = os.environ["GITHUB_RUN_NUMBER"]
COMMIT = os.environ["GITHUB_SHA"]
BUILD_ALL = os.environ["GITHUB_EVENT_NAME"] == "workflow_dispatch"
RELEASES = f"https://github.com/{REPOSITORY}/releases/download"
REPO_JSON = Path("repo.json")


def run(*command):
    subprocess.run(command, check=True)


def succeeds(*command):
    return subprocess.run(command, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL).returncode == 0


def has_changed(plugin, entry):
    """Compares the plugin's folder with the release that repo.json offers."""
    if entry is None:
        return True
    tag = entry["DownloadLinkInstall"].split("/")[-2]
    return not succeeds("git", "diff", "--quiet", tag, "HEAD", "--", plugin)


def build(plugin):
    """Returns the plugin's repo.json entry, its zip file and its release tag."""
    project = Path(plugin, f"{plugin}.csproj")
    # Dalamud only offers an update when the version goes up, so the third number is the number of this run.
    major, minor = re.search(r"<Version>(\d+)\.(\d+)", project.read_text(encoding="utf-8")).groups()
    version = f"{major}.{minor}.{RUN_NUMBER}.0"
    run("dotnet", "build", str(project), "-c", "Release", f"-p:Version={version}", f"-p:Author={OWNER}",
        f"-p:RepoUrl=https://github.com/{REPOSITORY}")

    package = f"{plugin}.zip"
    shutil.copy(next(Path(plugin, "bin").rglob(f"Release/{plugin}/latest.zip")), package)
    with zipfile.ZipFile(package) as content:
        entry = json.loads(content.read(f"{plugin}.json").decode("utf-8-sig"))
    if entry["AssemblyVersion"] != version:
        raise SystemExit(f"{plugin} was built as {entry['AssemblyVersion']} instead of {version}.")

    tag = f"{plugin}-v{version}"
    download = f"{RELEASES}/{tag}/{package}"
    entry.update(
        RepoUrl=f"https://github.com/{REPOSITORY}",
        DownloadLinkInstall=download,
        DownloadLinkUpdate=download,
        DownloadLinkTesting=download,
        DownloadCount=0,
        IsHide=False,
        IsTestingExclusive=False,
        LastUpdate=int(time.time()),
    )
    return entry, package, tag


def publish(package, tag):
    if succeeds("gh", "release", "view", tag):
        run("gh", "release", "upload", tag, package, "--clobber")
    else:
        run("gh", "release", "create", tag, package, "--title", tag.replace("-v", " "), "--target", COMMIT, "--notes", "")


plugins = sorted(path.stem for path in Path().glob("*/*.csproj") if path.stem == path.parent.name)
old = {x["InternalName"]: x for x in json.loads(REPO_JSON.read_text(encoding="utf-8"))} if REPO_JSON.exists() else {}

# Everything is built before anything is published, so one broken plugin does not leave a half-finished release.
built = {plugin: build(plugin) for plugin in plugins if BUILD_ALL or has_changed(plugin, old.get(plugin))}
for _, package, tag in built.values():
    publish(package, tag)

entries = [built[plugin][0] if plugin in built else old[plugin] for plugin in plugins]
REPO_JSON.write_text(json.dumps(entries, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
print("Published:", ", ".join(tag for _, _, tag in built.values()) or "nothing, no plugin has changed")
