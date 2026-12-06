// Changelog and version gate. Run with `node tools/check-changelogs.mjs`; CI and the release workflows run it too.
//
// Each language ships its packages in lockstep (one version per language), and each changelog has the same
// shape (see CONTRIBUTING.md#changelogs):
//
//   # <title>
//
//   ## Unreleased          (hand-written changelogs only: Python and .NET)
//
//   ## 0.2.0
//
//   ### Minor Changes
//
//   - ...
//
// Changesets writes the npm ones, one per package. This script fails when a changelog is missing, its title is
// wrong, a heading is out of shape or out of order, the packages of one language do not share a version, or the
// newest version heading is not that version.
import { readFileSync } from "node:fs";
import path from "node:path";

const root = path.resolve(import.meta.dirname, "..");
const read = (file) => readFileSync(path.join(root, file), "utf8");

const npmVersion = (dir) => JSON.parse(read(`${dir}/package.json`)).version;
const pyVersion = (dir) => read(`${dir}/pyproject.toml`).match(/^version = "([^"]+)"$/m)?.[1];

/** Each changelog: its title, the packages whose version it tracks, and whether it is written by hand. */
const CHANGELOGS = [
  ...["core", "nestjs", "express-zod", "trpc"].map((name) => {
    const dir = `packages/typescript/${name}`;
    return {
      file: `${dir}/CHANGELOG.md`,
      title: JSON.parse(read(`${dir}/package.json`)).name,
      versions: { [dir]: () => npmVersion(dir) },
      handWritten: false,
    };
  }),
  {
    file: "packages/python/CHANGELOG.md",
    title: "Contract Gate for Python",
    versions: Object.fromEntries(
      ["core", "fastapi", "flask", "django"].map((name) => {
        const dir = `packages/python/${name}`;
        return [`${dir}/pyproject.toml`, () => pyVersion(dir)];
      }),
    ),
    handWritten: true,
  },
  {
    file: "packages/dotnet/CHANGELOG.md",
    title: "Contract Gate for .NET",
    versions: {
      "packages/dotnet/Directory.Build.props": () =>
        read("packages/dotnet/Directory.Build.props").match(/<Version>([^<]+)<\/Version>/)?.[1],
    },
    handWritten: true,
  },
];

const SEMVER = /^(\d+)\.(\d+)\.(\d+)$/;
const SECTIONS = new Set(["Major Changes", "Minor Changes", "Patch Changes"]);

/** Negative when a < b. Both are plain x.y.z versions. */
const compare = (a, b) => {
  const [pa, pb] = [a, b].map((v) => v.match(SEMVER).slice(1).map(Number));
  return pa[0] - pb[0] || pa[1] - pb[1] || pa[2] - pb[2];
};

const problems = [];

// The npm packages are a fixed Changesets group: they must share a version too.
const npmVersions = new Set(
  CHANGELOGS.filter((c) => !c.handWritten).flatMap((c) => Object.values(c.versions).map((v) => v())),
);
if (npmVersions.size > 1) {
  problems.push(`packages/typescript/*/package.json: the @contract-gate/* packages must share one version, found ${[...npmVersions].join(", ")}`);
}

for (const changelog of CHANGELOGS) {
  const { file } = changelog;
  const report = (message) => problems.push(`${file}: ${message}`);

  const found = Object.entries(changelog.versions).map(([source, get]) => [source, get()]);
  const versions = new Set(found.map(([, v]) => v));
  if (versions.size > 1) {
    report(`the packages must share one version, found ${found.map(([s, v]) => `${v} in ${s}`).join(", ")}`);
    continue;
  }
  const [version] = versions;
  if (!version || !SEMVER.test(version)) {
    report(`cannot read a plain x.y.z version (found ${JSON.stringify(version)} in ${found[0][0]})`);
    continue;
  }

  let text;
  try {
    text = read(file);
  } catch {
    report("missing");
    continue;
  }

  const lines = text.split("\n");
  if (lines[0] !== `# ${changelog.title}`) report(`the first line must be "# ${changelog.title}"`);

  const releases = [];
  let sawUnreleased = false;
  let current = null;
  lines.forEach((line, index) => {
    const at = `line ${index + 1}`;
    if (line.startsWith("## ")) {
      const heading = line.slice(3);
      if (heading === "Unreleased") {
        if (!changelog.handWritten) report(`${at}: "## Unreleased" belongs only in hand-written changelogs`);
        else if (sawUnreleased || releases.length > 0) report(`${at}: "## Unreleased" must come first, once`);
        sawUnreleased = true;
        current = null;
        return;
      }
      if (!SEMVER.test(heading)) {
        report(`${at}: "${line}" must be "## x.y.z"${changelog.handWritten ? ' or "## Unreleased"' : ""}`);
        return;
      }
      const previous = releases.at(-1);
      if (previous && compare(heading, previous.version) >= 0) {
        report(`${at}: ${heading} must be lower than ${previous.version} above it (newest first)`);
      }
      current = { version: heading, entries: 0 };
      releases.push(current);
    } else if (line.startsWith("### ")) {
      if (!SECTIONS.has(line.slice(4))) report(`${at}: "${line}" must be one of ${[...SECTIONS].map((s) => `"### ${s}"`).join(", ")}`);
    } else if (line.startsWith("- ") && current) {
      current.entries += 1;
    }
  });

  if (changelog.handWritten && !sawUnreleased) report('missing the "## Unreleased" heading above the releases');
  const newest = releases[0];
  if (!newest) report(`no "## ${version}" heading for the current version`);
  else if (newest.version !== version) {
    report(`the newest heading is ${newest.version}, but the version is ${version}: rename "## Unreleased" to "## ${version}" when you bump it`);
  }
  // In a fixed group, Changesets writes "No changes in this release." for a package that only follows the others.
  if (changelog.handWritten) {
    for (const release of releases) {
      if (release.entries === 0) report(`"## ${release.version}" has no entries`);
    }
  }
}

if (problems.length > 0) {
  console.error(`Changelog check failed:\n${problems.map((p) => `  - ${p}`).join("\n")}`);
  process.exit(1);
}
console.log(`Changelogs OK (${CHANGELOGS.length} files).`);
