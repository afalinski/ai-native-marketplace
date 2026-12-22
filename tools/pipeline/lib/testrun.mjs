import { spawnSync } from "node:child_process";
import { existsSync } from "node:fs";
import path from "node:path";

const IGNORED = ["docs/", "tools/", ".claude/"];

// Maps src/<P>/... to tests/<P>.UnitTests and tests/<P>.FunctionalTests where those folders exist.
// A trailing ".API" is stripped; other suffixes are not (src/Ordering.Domain maps to nothing).
// A changed test project (tests/<P>.UnitTests or .FunctionalTests) is run too, so a change to a project
// without tests of its own can be covered by adding a test to another one.
export function mapTestProjects(files, repoRoot) {
  const unit = new Set();
  const functional = new Set();
  for (const raw of files) {
    const f = raw.replace(/\\/g, "/");
    if (IGNORED.some((p) => f.startsWith(p))) continue;
    const t = /^(tests\/[^/]+\.(UnitTests|FunctionalTests))\//.exec(f);
    if (t && existsSync(path.join(repoRoot, t[1]))) (t[2] === "UnitTests" ? unit : functional).add(t[1]);
    const m = /^src\/([^/]+)\//.exec(f);
    if (!m) continue;
    // src/Ordering.API -> tests/Ordering.UnitTests; the exact folder name is tried too.
    for (const name of new Set([m[1], m[1].replace(/\.API$/, "")])) {
      const u = `tests/${name}.UnitTests`;
      const fn = `tests/${name}.FunctionalTests`;
      if (existsSync(path.join(repoRoot, u))) unit.add(u);
      if (existsSync(path.join(repoRoot, fn))) functional.add(fn);
    }
  }
  return { unit: [...unit], functional: [...functional] };
}

// True when no .NET test could cover the change: only docs/, tools/ and root .md files changed.
function isUntestable(files) {
  return files.length > 0 && files.every((f) => /^(docs\/|tools\/|[^/]+\.md$)/.test(f.replace(/\\/g, "/")));
}

function tail(text, n = 200) {
  const lines = text.split(/\r?\n/);
  return lines.length > n ? lines.slice(-n).join("\n") : text;
}

export const BUILD_TIMEOUT_MS = 15 * 60_000;
export const TEST_TIMEOUT_MS = 30 * 60_000;

function exec(cwd, args, timeout) {
  const r = spawnSync("dotnet", args, {
    cwd, encoding: "utf8", shell: false, maxBuffer: 256 * 1024 * 1024, timeout,
    // English output: executedTests reads the summary labels.
    env: { ...process.env, MSBUILDDISABLENODEREUSE: "1", DOTNET_CLI_UI_LANGUAGE: "en" },
  });
  const out = `${r.stdout ?? ""}${r.stderr ?? ""}${r.error ? String(r.error) : ""}`;
  return { ok: r.status === 0, out, log: `$ dotnet ${args.join(" ")}\n${tail(out)}\n` };
}

// Tests that really ran: succeeded + failed from the Microsoft.Testing.Platform summary. Skipped tests
// do not count. No readable summary counts as 0, so an unknown output format fails closed.
function executedTests(output) {
  const plain = output.replace(/\x1b\[[0-9;]*m/g, "");
  return [...plain.matchAll(/^\s*(?:succeeded|failed):\s*(\d+)\s*$/gm)].reduce((sum, m) => sum + Number(m[1]), 0);
}

export function runBuild(wt, { exec: run = exec } = {}) {
  const r = run(wt, ["build", "eShop.Web.slnf"], BUILD_TIMEOUT_MS);
  return { ok: r.ok, log: r.log };
}

export function runTests(wt, files, { exec: run = exec } = {}) {
  const { unit, functional } = mapTestProjects(files, wt);
  const projects = [...unit, ...functional];
  const build = runBuild(wt, { exec: run });
  let log = build.log;
  const ran = [];
  let testsOk = true;
  let executed = 0;
  if (build.ok) {
    for (const p of projects) {
      const t = run(wt, ["test", "--project", p], TEST_TIMEOUT_MS);
      log += t.log;
      ran.push(p);
      executed += executedTests(t.out);
      if (!t.ok) testsOk = false;
    }
  }
  // A passing build proves nothing about behaviour: a round in which no test ran is a failed round.
  // The message goes into tests.txt, which the implementer and the reviewer read, and into escalation.md.
  const noTests = build.ok && executed === 0;
  const untestable = isUntestable(files);
  if (noTests) {
    const why = projects.length
      ? `${projects.join(", ")} executed 0 tests (all skipped or filtered out, none defined, or the run failed before any test)`
      : "no changed file maps to a test project, so the test step was skipped";
    log += untestable
      ? "NO TESTS RAN: nothing in this change is .NET-testable (only docs/, tools/ and root .md files changed). Make it by hand.\n"
      : `NO TESTS RAN: ${why}. This round fails. Add or change a test in tests/<Project>.UnitTests or tests/<Project>.FunctionalTests that covers the change.\n`;
  }
  return {
    green: build.ok && testsOk && !noTests,
    buildOk: build.ok,
    ran,
    noTests,
    untestable,
    log,
  };
}

export function dockerAvailable() {
  const r = spawnSync("docker", ["info"], { stdio: "ignore", shell: false });
  return r.status === 0;
}
