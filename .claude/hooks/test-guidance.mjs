// Self-test of scripts/dev/guidance-check.mjs: a section of test-gate.mjs, which gives it a throwaway repository.
// The expected lines are written out in full, so that a wrong line number or text fails.

import { spawnSync } from "node:child_process";
import { copyFileSync, mkdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const script = resolve(dirname(fileURLToPath(import.meta.url)), "..", "..", "scripts", "dev", "guidance-check.mjs");

export function guidanceCheck(repo, check) {
    copyFileSync(script, join(repo, "scripts/dev/guidance-check.mjs"));
    const write = (path, ...lines) => {
        mkdirSync(dirname(join(repo, path)), { recursive: true });
        writeFileSync(join(repo, path), `${lines.join("\n")}\n`);
    };
    const scan = (cwd = repo, env = {}) => spawnSync(process.execPath, [join(repo, "scripts/dev/guidance-check.mjs")], { cwd, encoding: "utf8", env: { ...process.env, ...env } });

    // Everything that is right, and what looks wrong but is not.
    const clean = {
        ".claude/agents/one.md": ["---", "name: one", "description: Does one thing - and \"quotes\" it, key:value too", "tools: Agent(two), Read, mcp__memory__*, Bash", "disallowedTools: Agent(Explore), Write", "model: claude-opus-5-5", "maxTurns: 40", "---", "", "Text."],
        ".claude/agents/two.md": ["---", "# A comment.", "name: two", "description: 'Two: it''s quoted'", "tools:", "  - Read", "  - Grep", "model: inherit", "---"],
        ".claude/skills/go/SKILL.md": ["---", "name: go", "description: \"Goes: now # not a comment\"", "argument-hint: \"[step]\"", "disable-model-invocation: true", "---"],
        ".claude/rules/plain.md": ["# No frontmatter", "", "---", "", "A line between rules."],
        ".claude/rules/scoped.md": ["---", "paths:", "  - \"src/**\"", "---"],
        "docs/plans/stage-9-plan.md": ["# Plan", "", "| # | Step | Agent | Status |", "|---|---|---|---|", "| 1 | [Old](stage-9/01-old.md) | `gone` | done |",
            "| | **A part** | | |", "| 2 | [New](stage-9/02-new.md) | `one` on `opus`; the run on `fintrack` by the developer (`scripts/x.ps1`, `Invoke-It`) | todo |",
            "", "A table without a status:", "", "| Agent | Model |", "|---|---|", "| `gone` | Opus |"],
        "docs/plans/stage-9/01-old.md": ["# Old", "", "**Agent:** `gone`."],
        "docs/plans/stage-9/02-new.md": ["# New", "", "- **Depends on:** `nothing-here`. **Agent:** `one`, then", "  `two`. **Note:** `gone` is not asked.", "- `gone` in the next item.", "",
            "```", "**Agent:** `gone`", "```"],
        "docs/My File.md": ["# Title `List<T>` & _more_ [link](x.md) ##", "", "## snake_case", "", "Twice", "-----", "", "## Twice", "", "## Zl 1.5 -- x", "", "<a id=\"c1\"></a>", "", "## Nested <<b>i> tag"],
        "docs/x.md": ["# X"],
        "docs/links.md": ["---", "key: [no](nowhere.md)", "---", "[a](My%20File.md) [b](<My File.md#title-listt--more-link>) [c](My%20File.md#snake_case)",
            "[d](My%20File.md#twice) [e](My%20File.md#twice-1) [f](My%20File.md#zl-15----x) [g](My%20File.md#c1) [s](My%20File.md#nested--tag)",
            "[h](/docs/x.md \"Title\") [i](plans/) [j](..) [k](#here) [![l](x.md)](x.md) <img src=\"x.md\">",
            "[m](https://example.com/nowhere) [n](mailto:someone@example.com) [o](//example.com/x)",
            "[p][ref] [ref][] [`q`][ref] arr[0][1] \\[r](nowhere.md)", "", "[ref]: x.md", "",
            "## Here", "", "`[code](nowhere.md)` and ``a ` [code](nowhere.md)`` <!-- [comment](nowhere.md) -->", "<!--", "[comment](nowhere.md)", "-->", "",
            "```md", "[fence](nowhere.md)", "~~~", "[still the fence](nowhere.md)", "```", "", "    [indented](nowhere.md)", "",
            "- item", "", "  ~~~", "  [fence](nowhere.md)", "  ~~~"],
    };
    for (const [path, lines] of Object.entries(clean)) write(path, ...lines);
    const good = scan();
    check("guidance: a clean repository, with the near misses", good.status === 0 && good.stdout === "guidance-check: 0 findings; 5 agents, skills and rules, 1 pending plan rows, 19 links.\n", `exit ${good.status}. ${good.stdout}${good.stderr}`);

    // An ignored file is not read, and it is no link target.
    write(".gitignore", ".claude/state/", ".claude/metrics/", "private.md");
    write("private.md", "[x](nowhere.md)");

    const cases = [
        // [name, file, lines, the expected findings]
        ["an unknown field of an agent", ".claude/agents/two.md", ["---", "name: two", "description: d", "max_turns: 3", "---"], [".claude/agents/two.md:4: unknown field \"max_turns\"; Claude Code ignores it"]],
        ["a name that is not the file's", ".claude/agents/two.md", ["---", "name: other", "description: d", "---"], [".claude/agents/two.md:2: \"name\" must be the file name, \"two\""]],
        ["no name and no description", ".claude/agents/two.md", ["---", "model: opus", "---"], [".claude/agents/two.md:1: no \"name\"", ".claude/agents/two.md:1: no \"description\""]],
        ["an empty description", ".claude/agents/two.md", ["---", "name: two", "description: \"\"", "---"], [".claude/agents/two.md:3: \"description\" is empty"]],
        ["no frontmatter", ".claude/agents/two.md", ["# Two"], [".claude/agents/two.md:1: the frontmatter must open with --- on line 1"]],
        ["frontmatter after a blank line", ".claude/rules/scoped.md", ["", "---", "paths:", "  - a", "---"], [".claude/rules/scoped.md:1: the frontmatter must open with --- on line 1"]],
        ["frontmatter not closed", ".claude/agents/two.md", ["---", "name: two"], [".claude/agents/two.md:1: the frontmatter is not closed with ---"]],
        ["a field twice", ".claude/agents/two.md", ["---", "name: two", "description: d", "name: two", "---"], [".claude/agents/two.md:4: the field \"name\" is there twice"]],
        ["a wrong model and turns", ".claude/agents/two.md", ["---", "name: two", "description: d", "model: sonet", "maxTurns: 1.5", "---"],
            [".claude/agents/two.md:4: \"model\" must be sonnet, opus, haiku, fable, inherit or a claude-* model ID", ".claude/agents/two.md:5: \"maxTurns\" must be a positive whole number"]],
        ["unknown tools and agents", ".claude/agents/two.md", ["---", "name: two", "description: d", "tools: Read, MultiEdit, Agent(one, gone)", "disallowedTools: Rm(x)", "---"],
            [".claude/agents/two.md:4: unknown tool \"MultiEdit\" in \"tools\"", ".claude/agents/two.md:4: \"tools\" names the agent \"gone\", which is not in .claude/agents", ".claude/agents/two.md:5: unknown tool \"Rm\" in \"disallowedTools\""]],
        ["invalid YAML", ".claude/agents/two.md", ["---", "name: two", "description: Reviews: all", "model: opus #x", "color: *red", "memory: \"open", "\teffort: low", "hooks:", "  Stop: []", "skills: |", "---"],
            [".claude/agents/two.md:3: an unquoted value with \": \" is invalid YAML", ".claude/agents/two.md:4: an unquoted value with \" #\" is cut off there (YAML); quote it",
                ".claude/agents/two.md:5: a value that starts with \"*\" must be quoted (YAML)", ".claude/agents/two.md:6: a quoted value that does not end correctly is invalid YAML",
                ".claude/agents/two.md:7: a tab in the indentation is invalid YAML", ".claude/agents/two.md:9: a YAML form that this check does not know", ".claude/agents/two.md:10: a value that starts with \"|\" must be quoted (YAML)"]],
        ["a skill's name and field", ".claude/skills/go/SKILL.md", ["---", "name: went", "description: d", "argument_hint: x", "---"],
            [".claude/skills/go/SKILL.md:4: unknown field \"argument_hint\"; Claude Code ignores it", ".claude/skills/go/SKILL.md:2: \"name\" must be the folder name, \"go\""]],
        ["a rule's field and empty paths", ".claude/rules/scoped.md", ["---", "globs: a", "paths:", "---"],
            [".claude/rules/scoped.md:2: unknown field \"globs\"; Claude Code ignores it", ".claude/rules/scoped.md:3: \"paths\" must be a list with at least one pattern"]],
        ["paths as one string", ".claude/rules/scoped.md", ["---", "paths: src", "---"], [".claude/rules/scoped.md:2: \"paths\" must be a list with at least one pattern"]],
        ["a removed agent in a pending row and its step file", "docs/plans/stage-9-plan.md", ["| # | Step | Agent | Status |", "|---|---|---|---|", "| 1 | [Old](stage-9/01-old.md) | `gone` | blocked |"],
            ["docs/plans/stage-9-plan.md:3: the agent \"gone\" is not in .claude/agents", "docs/plans/stage-9/01-old.md:3: the agent \"gone\" is not in .claude/agents"]],
        ["a wrapped Agent field", "docs/plans/stage-9/02-new.md", ["# New", "", "**Agent:** `one`, and", "then `gone`."], ["docs/plans/stage-9/02-new.md:4: the agent \"gone\" is not in .claude/agents"]],
        ["a step file without an Agent field", "docs/plans/stage-9/02-new.md", ["# New", "", "**Agent files:** `gone`."], ["docs/plans/stage-9-plan.md:7: the step file docs/plans/stage-9/02-new.md has no \"**Agent:**\" field"]],
        ["a missing step file", "docs/plans/stage-9-plan.md", ["| # | Step | Agent | Status |", "|---|---|---|---|", "| 3 | [None](stage-9/03-none.md) | `one` | in progress |"],
            ["docs/plans/stage-9-plan.md:3: the step file docs/plans/stage-9/03-none.md does not exist", "docs/plans/stage-9-plan.md:3: broken link \"stage-9/03-none.md\": git lists no such file or folder (case counts)"]],
        ["broken links", "docs/links.md", ["[a](nowhere.md)", "![b](My%20file.md)", "[c](../../other) [d](x.md/) [e](%zz.md) [f](../private.md)", "[g](My%20File.md#twice-2) [h](#none)", "<a href=\"gone.md\">i</a>", "[`j`](gone.md)"],
            ["docs/links.md:1: broken link \"nowhere.md\": git lists no such file or folder (case counts)", "docs/links.md:2: broken link \"My%20file.md\": git lists no such file or folder (case counts)",
                "docs/links.md:3: broken link \"../../other\": it points outside the repository", "docs/links.md:3: broken link \"x.md/\": git lists no such file or folder (case counts)",
                "docs/links.md:3: broken link \"%zz.md\": it is not correctly URL-encoded", "docs/links.md:3: broken link \"../private.md\": git lists no such file or folder (case counts)",
                "docs/links.md:4: broken link \"My%20File.md#twice-2\": docs/My File.md has no heading or anchor \"#twice-2\"", "docs/links.md:4: broken link \"#none\": docs/links.md has no heading or anchor \"#none\"",
                "docs/links.md:6: broken link \"gone.md\": git lists no such file or folder (case counts)", "docs/links.md:5: broken link \"gone.md\": git lists no such file or folder (case counts)"]],
        ["reference links", "docs/links.md", ["[a][none] and [b][]", "", "[c]: gone.md"],
            ["docs/links.md:3: broken link \"gone.md\": git lists no such file or folder (case counts)", "docs/links.md:1: no definition for the link label \"[none]\"", "docs/links.md:1: no definition for the link label \"[b]\""]],
    ];
    for (const [name, file, lines, expected] of cases) {
        write(file, ...lines);
        const { status, stdout, stderr } = scan();
        const got = stdout.trimEnd().split("\n");
        const summary = got.pop();
        check(`guidance: ${name}`, status === 1 && got.join("\n") === expected.join("\n") && summary.startsWith(`guidance-check: ${expected.length} findings;`), `exit ${status}. ${stdout}${stderr}`);
        if (clean[file]) write(file, ...clean[file]);
        else rmSync(join(repo, file));
    }

    const outside = scan(tmpdir(), { GIT_DIR: join(repo, "no-such-folder") });
    check("guidance: without git it could not run", outside.status === 2 && outside.stdout.startsWith("guidance-check: could not run: "), `exit ${outside.status}. ${outside.stdout}${outside.stderr}`);
}
