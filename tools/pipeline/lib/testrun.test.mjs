import { test } from "node:test";
import assert from "node:assert/strict";
import { mkdtempSync, mkdirSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { mapTestProjects, runTests } from "./testrun.mjs";

function tree() {
  const dir = mkdtempSync(path.join(tmpdir(), "pipe-tr-"));
  mkdirSync(path.join(dir, "tests/Ordering.UnitTests"), { recursive: true });
  mkdirSync(path.join(dir, "tests/Ordering.FunctionalTests"), { recursive: true });
  return dir;
}

test("maps src project to existing test projects, ignores docs", () => {
  const dir = tree();
  try {
    assert.deepEqual(
      mapTestProjects(["src/Ordering.API/Apis/OrdersApi.cs", "docs/x.md"], dir),
      { unit: ["tests/Ordering.UnitTests"], functional: ["tests/Ordering.FunctionalTests"] });
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test("docs-only maps to nothing", () => {
  const dir = tree();
  try {
    assert.deepEqual(mapTestProjects(["docs/x.md"], dir), { unit: [], functional: [] });
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test("missing test folders and tools/.claude are ignored; backslashes normalised", () => {
  const dir = tree();
  try {
    assert.deepEqual(
      mapTestProjects(["tools/a.mjs", ".claude/x", "src\\Basket.API\\a.cs", "src/Ordering.Domain/x.cs"], dir),
      { unit: [], functional: [] });
    assert.deepEqual(
      mapTestProjects(["src\\Ordering.API\\a.cs"], dir),
      { unit: ["tests/Ordering.UnitTests"], functional: ["tests/Ordering.FunctionalTests"] });
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test("a changed test project is mapped too (src/Ordering.Domain has no test project of its own)", () => {
  const dir = tree();
  try {
    assert.deepEqual(
      mapTestProjects(["src/Ordering.Domain/x.cs", "tests/Ordering.UnitTests/XTest.cs", "tests/Nope.UnitTests/y.cs", "tests/README.md"], dir),
      { unit: ["tests/Ordering.UnitTests"], functional: [] });
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

const summary = (succeeded, skipped = 0) =>
  `Test run summary: Passed!\n  total: ${succeeded + skipped}\n  failed: 0\n  succeeded: ${succeeded}\n  skipped: ${skipped}\n`;
const fakeExec = ({ buildOk = true, testOk = true, out = summary(3) } = {}) => (_cwd, args) =>
  args[0] === "build" ? { ok: buildOk, out: "", log: "$ dotnet build\n" } : { ok: testOk, out, log: `$ dotnet test\n${out}` };

function withTree(files, exec) {
  const dir = tree();
  try {
    return runTests(dir, files, { exec });
  } finally { rmSync(dir, { recursive: true, force: true }); }
}

test("runTests: a passing build with no test step is not green, and the log says why", () => {
  const r = withTree(["src/Ordering.Domain/x.cs"], fakeExec());
  assert.equal(r.green, false);
  assert.equal(r.buildOk, true);
  assert.equal(r.noTests, true);
  assert.match(r.log, /NO TESTS RAN: no changed file maps to a test project/);
});

test("runTests: a test step that executes nothing (all skipped, or zero matched) is not green", () => {
  for (const exec of [fakeExec({ out: summary(0, 4) }), fakeExec({ testOk: false, out: summary(0) })]) {
    const r = withTree(["src/Ordering.API/a.cs"], exec);
    assert.equal(r.green, false);
    assert.equal(r.noTests, true);
    assert.match(r.log, /NO TESTS RAN: tests\/Ordering\.UnitTests, tests\/Ordering\.FunctionalTests executed 0 tests/);
  }
});

test("runTests: executed tests and a green build are green", () => {
  const r = withTree(["src/Ordering.API/a.cs"], fakeExec());
  assert.equal(r.green, true);
  assert.equal(r.noTests, false);
  assert.doesNotMatch(r.log, /NO TESTS RAN/);
});

test("runTests: a failed build is red for that reason, without the zero-tests message", () => {
  const r = withTree(["src/Ordering.API/a.cs"], fakeExec({ buildOk: false }));
  assert.equal(r.green, false);
  assert.equal(r.noTests, false);
  assert.doesNotMatch(r.log, /NO TESTS RAN/);
});

test("runTests: only docs/, tools/ and root .md files changed -> untestable", () => {
  const r = withTree(["docs/a/b.md", "tools\\pipeline\\x.mjs", "README.md"], fakeExec());
  assert.equal(r.untestable, true);
  assert.equal(r.green, false);
  assert.match(r.log, /NO TESTS RAN: nothing in this change is \.NET-testable/);
  for (const files of [[], ["README.md", "src/Ordering.Domain/x.cs"], ["src/Ordering.API/README.md"], ["eShop.Web.slnf"]]) {
    assert.equal(withTree(files, fakeExec()).untestable, false, files.join());
  }
});

// Summary copied from a real MSTest run with one failing test; the run printed no colours when
// redirected, so the ANSI codes around the lines are added by hand.
const FAILED_SUMMARY = (succeeded) =>
  `\x1b[31mTest run summary: Failed!\x1b[0m\n  total: ${succeeded + 1}\n\x1b[31;1m  failed: 1\x1b[0m\n\x1b[32m  succeeded: ${succeeded}\x1b[0m\n  skipped: 0\n  duration: 1s 398ms\nTest run completed with non-success exit code: 2 (see: https://aka.ms/testingplatform/exitcodes)\n`;

test("runTests: failed tests count as executed, also in coloured output", () => {
  for (const succeeded of [8, 0]) {
    const r = withTree(["src/Ordering.API/a.cs"], fakeExec({ testOk: false, out: FAILED_SUMMARY(succeeded) }));
    assert.equal(r.noTests, false);
    assert.equal(r.green, false);
  }
});
