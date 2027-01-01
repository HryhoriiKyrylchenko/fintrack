// Checks the files that tell agents what to do, and the links of the documents. Run by scripts/dev/verify.ps1
// and by CI (ci.yml).
//
//   node scripts/dev/guidance-check.mjs
//
// 1. The frontmatter of agents, skills and rules. Claude Code ignores a field it does not know without a word.
// 2. The agents of the plan steps that are not done: each name exists in .claude/agents. Finished steps are history.
// 3. The relative links, images and #fragments of every *.md.
// 4. The names in backticks in agents and rules, without the frontmatter and the code blocks:
//    - a repository path exists among the files and folders git lists, or is ignored. A path is a word with a known
//      extension, with a "/" at its end, or with a "/" and a first part that names a folder. It may start at any
//      folder, and <x>, NN, *, ** and ... stand for anything.
//    - a PascalCase name is a word of a .cs, .razor or .csproj file that git lists. Not looked at: commands,
//      PowerShell's [type]::member, hyphenated words, tool names of Claude Code and the exceptions below.
//
// It looks at the files that git lists, so names are case-exact as on Linux, and it never reads an ignored file.
//
// Exit code: 0 clean, 1 findings, 2 the check could not run.
// Test: node .claude/hooks/test-hooks.mjs. No npm package.

import { execFileSync } from "node:child_process";
import { existsSync, readFileSync } from "node:fs";
import { basename, join, posix } from "node:path";

// The fields and values that Claude Code reads. Add here what a newer version documents.
// https://code.claude.com/docs/en/sub-agents#frontmatter-reference (read 29 Dec 2026)
const agentFields = ["name", "description", "tools", "disallowedTools", "model", "permissionMode", "maxTurns", "autoCompactWindow", "skills",
    "mcpServers", "hooks", "memory", "background", "omitClaudeMd", "effort", "isolation", "color", "initialPrompt", "experimental"];
const modelAliases = ["sonnet", "opus", "haiku", "fable", "inherit"];
// https://code.claude.com/docs/en/skills#frontmatter-reference (read 29 Dec 2026)
const skillFields = ["name", "description", "when_to_use", "argument-hint", "arguments", "disable-model-invocation", "user-invocable",
    "allowed-tools", "disallowed-tools", "model", "effort", "context", "agent", "background", "hooks", "paths", "shell", "metadata",
    "license", "compatibility"];
// https://code.claude.com/docs/en/memory#rule-frontmatter-reference (read 29 Dec 2026)
const ruleFields = ["paths"];
// https://code.claude.com/docs/en/tools-reference (read 29 Dec 2026); Task is the earlier name of Agent.
const knownTools = new Set(("Agent Artifact AskUserQuestion Bash CodeHost CronCreate CronDelete CronList Edit EndConversation EnterPlanMode "
    + "EnterWorktree ExitPlanMode ExitWorktree Glob Grep ListAgents ListConnectors ListMcpResourcesTool ListPlugins ListSkills LSP McpEvents "
    + "Monitor NotebookEdit PowerShell propose_skills PushNotification Read ReadMcpResourceTool ReadNotifications RemoteTrigger REPL "
    + "ReportFindings ScheduleWakeup SearchMcpRegistry SearchPlugins SearchSkills SendFeedback SendMessage SendUserFile ShareOnboardingGuide "
    + "Skill SubagentHandback SuggestConnectors SuggestPluginInstall SuggestSkills Task TaskCreate TaskGet TaskList TaskOutput TaskStop "
    + "TaskUpdate TodoWrite ToolSearch WaitForMcpServers WebFetch WebSearch Workflow Write").split(" "));
const builtInAgents = ["Explore", "Plan", "general-purpose"];
// Words that an Agent field of a plan may put in backticks and that are no agent: a database, a branch, a model.
const notAgents = new Set(["fintrack", "main", ...modelAliases]);

// Check 4. A word with one of these endings is a file.
const fileName = /\.(?:md|mjs|js|json|ps1|cs|razor|csproj|resx|props|targets|css|html|yml|yaml|sln|slnx|editorconfig)$/;
// A span that starts with one of these and goes on is a command, and one with "]::" is PowerShell: their words are
// no C# names of this repository.
const notCode = /^(?:claude|dotnet|gh|git|grep|mongosh|node|npm|pwsh|python3?|sed)\s|\]::/;
// Words that look like a path and are none.
const notPaths = new Set([
    "stage-<phase>/NN-short-name", // the form of a branch name
    "NN-short-name.md", // the form of a step file's name
    "*.session.json", "<database>.session.json", // written by an end-to-end run, into the ignored TestResults
]);
// PascalCase words that are no C# names of this repository. Keep it short.
const notNames = new Set([
    "AzureFunctionsJobHost__id", // a setting of the Functions host, named as the one not to use
    "NuGetAudit", // an MSBuild property of the SDK that no project sets
    "TValidator", // a type parameter in a signature of a NuGet package
]);

const findings = [];
let root, files, folders;
let guidanceFiles = 0, pendingRows = 0, links = 0, names = 0;

try {
    root = git("rev-parse", "--show-toplevel").trim();
    files = new Set(git("ls-files", "-z", "--cached", "--others", "--exclude-standard").split("\0")
        .filter(path => path && existsSync(join(root, path))));
    folders = new Set([""]);
    for (const file of files) for (let dir = posix.dirname(file); dir !== "."; dir = posix.dirname(dir)) folders.add(dir);
    const agents = new Set([...files].filter(isAgent).map(path => basename(path, ".md")));
    for (const path of [...files].sort()) {
        if (isAgent(path)) checkAgent(path, agents);
        else if (/^\.claude\/skills\/[^/]+\/SKILL\.md$/.test(path)) checkSkill(path);
        else if (/^\.claude\/rules\/.+\.md$/.test(path)) checkRule(path);
    }
    for (const path of [...files].sort()) if (/^docs\/plans\/[^/]+-plan\.md$/.test(path)) checkPlan(path, agents);
    checkNames([...files].sort().filter(path => isAgent(path) || /^\.claude\/rules\/.+\.md$/.test(path)));
    const documents = new Map();
    for (const path of [...files].sort()) if (path.endsWith(".md")) checkLinks(path, documents);
} catch (error) {
    console.log(`guidance-check: could not run: ${error.message.split("\n")[0]}`);
    process.exit(2);
}

for (const finding of findings) console.log(finding);
console.log(`guidance-check: ${findings.length} findings; ${guidanceFiles} agents, skills and rules, ${pendingRows} pending plan rows, ${links} links, ${names} names in backticks.`);
process.exit(findings.length ? 1 : 0);

function git(...args) {
    return execFileSync("git", ["-c", "core.quotePath=false", ...args], { cwd: root, encoding: "utf8", maxBuffer: 64 * 1024 * 1024, stdio: ["ignore", "pipe", "pipe"] });
}

function read(path) {
    return readFileSync(join(root, path), "utf8").replace(/\r\n/g, "\n");
}

function report(path, line, problem) {
    findings.push(`${path}:${line}: ${problem}`);
}

function isAgent(path) {
    return /^\.claude\/agents\/.+\.md$/.test(path);
}

// ---- Frontmatter ----

// The YAML that these files use: "key: value" with a plain or quoted value, and a list of such values below a key.
// Anything else is a finding. Returns the fields (name -> { value, line }), or null without a closed block on line 1.
function frontmatter(path, required) {
    const lines = read(path).split("\n");
    if (lines[0] !== "---") {
        const first = lines.findIndex(line => line.replace(/^\uFEFF/, "").trim() !== "");
        const misplaced = first >= 0 && lines[first].replace(/^\uFEFF/, "").trim() === "---";
        if (required || misplaced) report(path, 1, "the frontmatter must open with --- on line 1");
        return null;
    }
    const end = lines.indexOf("---", 1);
    if (end < 0) {
        report(path, 1, "the frontmatter is not closed with ---");
        return null;
    }
    const fields = new Map();
    let list = null;
    for (let i = 1; i < end; i++) {
        const line = lines[i], number = i + 1;
        if (/^ *\t/.test(line)) {
            report(path, number, "a tab in the indentation is invalid YAML");
            continue;
        }
        if (/^\s*(#.*)?$/.test(line)) continue;
        const item = /^( *)-(?: +(.*))?$/.exec(line);
        if (item && list) {
            list.indent ??= item[1].length;
            if (item[1].length !== list.indent) report(path, number, "the list items have different indentation");
            const value = scalar(path, number, item[2] ?? "");
            if (value !== null) list.value.push(value);
            continue;
        }
        const pair = /^([A-Za-z_][A-Za-z0-9_-]*):(?: +(.*))?$/.exec(line);
        if (!pair) {
            report(path, number, "a YAML form that this check does not know");
            continue;
        }
        const [, key, rest = ""] = pair;
        const text = rest.trim();
        if (fields.has(key)) report(path, number, `the field "${key}" is there twice`);
        const empty = text === "" || text.startsWith("#");
        // A key without a value starts a list, or is empty.
        // null: a value that is a finding already, so nothing else is said about it.
        const field = { value: empty ? [] : scalar(path, number, text), line: number };
        list = empty ? field : null;
        fields.set(key, field);
    }
    return fields;
}

// One value on one line, or null when it is a finding.
function scalar(path, line, text) {
    text = text.trim();
    const quoted = /^"((?:[^"\\]|\\["\\/0abtnvfre ]|\\x[0-9A-Fa-f]{2}|\\u[0-9A-Fa-f]{4})*)"(?: +#.*)?$/.exec(text)
        ?? /^'((?:[^']|'')*)'(?: +#.*)?$/.exec(text);
    if (quoted) return text[0] === "'" ? quoted[1].replace(/''/g, "'") : quoted[1].replace(/\\(["\\/])/g, "$1");
    const problem = text === "" ? "an empty list item"
        : /^["']/.test(text) ? "a quoted value that does not end correctly is invalid YAML"
        : /^(?:[,[\]{}#&*!|>%@`]|[-?:](?: |$))/.test(text) ? `a value that starts with "${text[0]}" must be quoted (YAML)`
        : /: |:$/.test(text) ? "an unquoted value with \": \" is invalid YAML"
        : / #/.test(text) ? "an unquoted value with \" #\" is cut off there (YAML); quote it"
        : null;
    if (!problem) return text;
    report(path, line, problem);
    return null;
}

function knownFields(path, fields, known) {
    for (const [key, { line }] of fields) if (!known.includes(key)) report(path, line, `unknown field "${key}"; Claude Code ignores it`);
}

function nameAndDescription(path, fields, expected, what) {
    const name = fields.get("name"), description = fields.get("description");
    if (!name) report(path, 1, "no \"name\"");
    else if (name.value !== null && name.value !== expected) report(path, name.line, `"name" must be the ${what} name, "${expected}"`);
    if (!description) report(path, 1, "no \"description\"");
    else if (description.value !== null && (typeof description.value !== "string" || !description.value.trim())) report(path, description.line, "\"description\" is empty");
}

function checkAgent(path, agents) {
    guidanceFiles++;
    const fields = frontmatter(path, true);
    if (!fields) return;
    knownFields(path, fields, agentFields);
    nameAndDescription(path, fields, basename(path, ".md"), "file");
    const model = fields.get("model");
    if (model && model.value !== null && !(typeof model.value === "string" && (modelAliases.includes(model.value) || /^claude-[a-z0-9.-]+(\[1m\])?$/.test(model.value)))) {
        report(path, model.line, `"model" must be ${modelAliases.join(", ")} or a claude-* model ID`);
    }
    const turns = fields.get("maxTurns");
    if (turns && turns.value !== null && !/^[1-9]\d*$/.test(turns.value)) report(path, turns.line, "\"maxTurns\" must be a positive whole number");
    for (const key of ["tools", "disallowedTools"]) {
        const field = fields.get(key);
        if (!field || field.value === null) continue;
        // A comma inside Agent(a, b) does not end the entry.
        const entries = Array.isArray(field.value) ? field.value : field.value.split(/,(?![^()]*\))/);
        for (const entry of entries.map(text => text.trim()).filter(Boolean)) {
            const [, tool, inner] = /^([^()]+?)(?:\((.*)\))?$/.exec(entry) ?? [null, entry];
            if (!knownTools.has(tool) && !tool.startsWith("mcp__")) report(path, field.line, `unknown tool "${tool}" in "${key}"`);
            if (tool !== "Agent" && tool !== "Task") continue;
            for (const name of (inner ?? "").split(",").map(text => text.trim()).filter(Boolean)) {
                const builtIn = key === "disallowedTools" && builtInAgents.includes(name);
                if (!agents.has(name) && !builtIn) report(path, field.line, `"${key}" names the agent "${name}", which is not in .claude/agents`);
            }
        }
    }
}

function checkSkill(path) {
    guidanceFiles++;
    const fields = frontmatter(path, true);
    if (!fields) return;
    knownFields(path, fields, skillFields);
    nameAndDescription(path, fields, basename(posix.dirname(path)), "folder");
}

function checkRule(path) {
    guidanceFiles++;
    const fields = frontmatter(path, false);
    if (!fields) return;
    knownFields(path, fields, ruleFields);
    const paths = fields.get("paths");
    if (paths && paths.value !== null && !(Array.isArray(paths.value) && paths.value.length)) report(path, paths.line, "\"paths\" must be a list with at least one pattern");
}

// ---- Agents of pending plan steps ----

function checkPlan(path, agents) {
    const lines = markdown(path).visible.split("\n");
    const cells = line => line.trim().replace(/^\||\|$/g, "").split(/(?<!\\)\|/).map(cell => cell.trim());
    for (let i = 0; i + 1 < lines.length; i++) {
        if (!lines[i].trim().startsWith("|") || !/^\s*\|[\s|:-]+$/.test(lines[i + 1])) continue;
        const header = cells(lines[i]);
        const agent = header.indexOf("Agent"), status = header.indexOf("Status"), step = header.indexOf("Step");
        for (i += 2; i < lines.length && lines[i].trim().startsWith("|"); i++) {
            const row = cells(lines[i]);
            if (agent < 0 || status < 0 || row[status] === "done") continue;
            const names = agentNames(row[agent] ?? "");
            const link = /\]\(([^)\s#]+\.md)(?:#[^)]*)?\)/.exec(step >= 0 ? row[step] ?? "" : row.filter((_, n) => n !== agent).join(" "));
            if (names.length || link) pendingRows++;
            for (const name of names) if (!agents.has(name)) report(path, i + 1, `the agent "${name}" is not in .claude/agents`);
            if (link) checkStepFile(path, i + 1, posix.join(posix.dirname(path), link[1]), agents);
        }
        i--;
    }
}

function checkStepFile(plan, row, path, agents) {
    if (!files.has(path)) {
        report(plan, row, `the step file ${path} does not exist`);
        return;
    }
    const lines = markdown(path).visible.split("\n");
    let found = false;
    for (let i = 0; i < lines.length; i++) {
        const start = lines[i].indexOf("**Agent:**");
        if (start < 0) continue;
        found = true;
        let text = lines[i].slice(start + "**Agent:**".length);
        for (let n = i; ;) {
            // The next field on the same line ends this one.
            const next = text.search(/\*\*[^*]+:\*\*/);
            for (const name of agentNames(next < 0 ? text : text.slice(0, next))) {
                if (!agents.has(name)) report(path, n + 1, `the agent "${name}" is not in .claude/agents`);
            }
            text = lines[++n];
            if (next >= 0 || text === undefined || /^\s*$|^\s*(?:[-*+]|\d+\.)\s|^\s*#|^\s*\*\*[^*]+:\*\*/.test(text)) break;
        }
    }
    if (!found) report(plan, row, `the step file ${path} has no "**Agent:**" field`);
}

function agentNames(text) {
    return [...text.matchAll(/`([^`]+)`/g)].map(match => match[1]).filter(name => /^[a-z][a-z-]*$/.test(name) && !notAgents.has(name));
}

// ---- Names in backticks ----

function checkNames(paths) {
    const words = new Set();
    for (const path of files) if (/\.(?:cs|razor|csproj)$/.test(path)) for (const [word] of read(path).matchAll(/\w+/g)) words.add(word);
    const entries = [...files, ...folders].filter(Boolean);
    const folderNames = [...new Set([...folders].filter(Boolean).map(folder => posix.basename(folder)))];
    const missing = [];
    for (const path of paths) {
        const { visible, spans } = markdown(path);
        for (const { index, text } of spans) {
            const line = visible.slice(0, index).split("\n").length;
            const rest = [];
            for (const word of text.trim().split(/\s+/)) {
                const target = word.replace(/[,;:]+$/, "").replace(/#.*$/, "").replace(/^(?:\.\.?\/)+/, "");
                if (!isPath(target, folderNames)) {
                    rest.push(word);
                    continue;
                }
                names++;
                if (!notPaths.has(target) && !exists(target, entries)) missing.push({ path, line, target });
            }
            if (!notCode.test(text.trim())) checkWords(path, line, rest.join(" "), words);
        }
    }
    // An ignored file or folder (local settings, build output) is in no list and still right.
    const skipped = ignored(missing.map(({ target }) => target));
    for (const { path, line, target } of missing) {
        if (!skipped.has(target)) report(path, line, `the path "${target}" is not among the files and folders git lists (case counts)`);
    }
}

// A route or a slash command starts with "/", and a URL, a MIME type or code has characters that no path here has.
function isPath(word, folderNames) {
    if (!/^[\w.\-/<>*]+$/.test(word) || word.startsWith("/")) return false;
    if (fileName.test(word) || word.endsWith("/")) return true;
    if (!word.includes("/")) return false;
    const first = new RegExp(`^${pattern(word.split("/")[0])}$`);
    return folderNames.some(name => first.test(name));
}

// At any folder of the tree. A name without an extension may also be that of a C# file or a component.
function exists(word, entries) {
    const folder = word.endsWith("/");
    const end = folder || fileName.test(word) ? "" : "(?:\\.cs|\\.razor)?";
    const full = new RegExp(`(?:^|/)${pattern(word.replace(/\/$/, ""))}${end}$`);
    return entries.some(entry => full.test(entry) && (!folder || folders.has(entry)));
}

// The placeholders of the guidance as a regular expression.
function pattern(word) {
    const wildcards = { "**": ".*", "...": ".*", "*": "[^/]*" };
    return word.split(/(\*\*|\*|<[^<>]*>|(?<![A-Za-z])NN(?![A-Za-z])|\.\.\.)/)
        .map((part, i) => i % 2 ? wildcards[part] ?? "[^/]+" : part.replace(/[.+?^${}()|[\]\\]/g, "\\$&"))
        .join("");
}

function ignored(paths) {
    if (paths.length === 0) return new Set();
    try {
        return new Set(execFileSync("git", ["check-ignore", "-z", "--stdin"], { cwd: root, encoding: "utf8", input: paths.join("\0"), stdio: ["pipe", "pipe", "pipe"] }).split("\0"));
    } catch (error) {
        if (error.status === 1) return new Set(); // none of them
        throw error;
    }
}

function checkWords(path, line, text, words) {
    // <x> is a placeholder after "." or before the rest of a name (<Context>MongoMapping), and * next to a name.
    // Anywhere else, what is between < and > is a name: a type argument or a component.
    const marked = text.replace(/(?<=\.)<\w+>|<\w+>(?=\w)|\*/g, "\u0001");
    for (const [word] of marked.matchAll(/(?<![\w\u0001-])[\w\u0001]+(?![\w\u0001-])/g)) {
        const parts = word.split("\u0001");
        const literal = parts.join("");
        // PascalCase: a capital first, and a small letter somewhere; not NU1903, V1 or T.
        if (!/^[A-Z]/.test(literal) || !/[a-z]/.test(literal) || notNames.has(literal) || knownTools.has(literal)) continue;
        names++;
        if (parts.length === 1 ? words.has(word) : [...words].some(found => new RegExp(`^${parts.join("\\w+")}$`).test(found))) continue;
        report(path, line, `"${word.replaceAll("\u0001", "*")}" is not a name in any .cs, .razor or .csproj file`);
    }
}

// ---- Markdown ----

// Two copies of a document with the same lines and columns: "visible" without code blocks, comments and
// frontmatter; "prose" also without inline code. "spans" is that inline code, with its place.
function markdown(path) {
    const lines = read(path).split("\n");
    if (lines[0] === "---") {
        const end = lines.indexOf("---", 1);
        if (end > 0) lines.fill("", 0, end + 1);
    }
    let fence = null, list = false, indented = false, blank = true;
    for (let i = 0; i < lines.length; i++) {
        const line = lines[i].replace(/^(?: {0,3}> ?)+/, "");
        if (fence) {
            const close = /^\s*(`{3,}|~{3,})\s*$/.exec(line);
            if (close && close[1].startsWith(fence)) fence = null;
            lines[i] = "";
            continue;
        }
        const open = /^\s*(?:(?:[-*+]|\d+\.) +)?(`{3,}(?=[^`]*$)|~{3,})/.exec(line);
        if (open) {
            fence = open[1];
            lines[i] = "";
            continue;
        }
        const empty = line.trim() === "";
        // Four spaces make a code block after a blank line, but not inside a list.
        indented = !empty && !list && /^(?: {4}|\t)/.test(line) && (blank || indented);
        if (!empty) {
            if (/^\s*(?:[-*+]|\d+\.)\s/.test(line)) list = true;
            else if (!/^\s/.test(line) && blank) list = false;
        }
        blank = empty;
        if (indented) lines[i] = "";
    }

    const text = lines.join("\n");
    const visible = text.split(""), prose = text.split("");
    const erase = (from, to, ...copies) => {
        for (let i = from; i < to; i++) if (text[i] !== "\n") for (const copy of copies) copy[i] = " ";
    };
    const spans = [];
    const token = /\\[\s\S]|`+|<!--/g;
    const paragraphEnd = /\n[ \t]*\n/g;
    for (let match; (match = token.exec(text));) {
        const [found] = match;
        if (found === "<!--") {
            let end = text.indexOf("-->", match.index + 4);
            // Without an end it hides the rest only when it starts a line.
            if (end < 0 && !/(^|\n) {0,3}$/.test(text.slice(Math.max(0, match.index - 4), match.index))) continue;
            end = end < 0 ? text.length : end + 3;
            erase(match.index, end, visible, prose);
            token.lastIndex = end;
        } else if (found[0] === "`") {
            paragraphEnd.lastIndex = token.lastIndex;
            const limit = paragraphEnd.exec(text)?.index ?? text.length;
            const close = new RegExp(`(?<!\`)\`{${found.length}}(?!\`)`, "g");
            close.lastIndex = token.lastIndex;
            const end = close.exec(text);
            if (!end || end.index >= limit) continue;
            erase(match.index, close.lastIndex, prose);
            spans.push({ index: match.index, text: text.slice(token.lastIndex, end.index) });
            token.lastIndex = close.lastIndex;
        }
    }
    return { visible: visible.join(""), prose: prose.join(""), spans };
}

// The fragments that a document answers to: its headings by GitHub's rules, and its HTML ids and names.
function anchors(path) {
    const { visible, prose } = markdown(path);
    const found = new Set(), counts = new Map();
    const add = heading => {
        const base = slug(heading);
        let name = base;
        while (counts.has(name)) {
            counts.set(base, counts.get(base) + 1);
            name = `${base}-${counts.get(base)}`;
        }
        counts.set(name, 0);
        found.add(name);
    };
    let paragraph = [];
    for (const raw of visible.split("\n")) {
        const line = raw.replace(/^(?: {0,3}> ?)+/, "");
        const atx = /^ {0,3}#{1,6}(?:[ \t]+(.*?))?[ \t]*$/.exec(line);
        if (atx) add((atx[1] ?? "").replace(/(^|[ \t])#+$/, ""));
        else if (paragraph.length && /^ {0,3}(=+|-+)[ \t]*$/.test(line)) add(paragraph.join("\n"));
        else if (line.trim() && !/^\s*(?:[-*+]\s|\d+\.\s|\|)/.test(line)) {
            paragraph.push(line.trim());
            continue;
        }
        paragraph = [];
    }
    for (const match of prose.matchAll(/<[a-z][^<>]*?\s(?:id|name)\s*=\s*["']([^"']+)["']/gi)) found.add(match[1]);
    return found;
}

function slug(heading) {
    const code = [];
    let text = heading.trim()
        .replace(/(`+)(.+?)\1/g, (_, ticks, inner) => `\u0000${code.push(inner) - 1}\u0000`)
        .replace(/!\[[^\]]*\]\([^)]*\)/g, "")
        .replace(/\[([^\]]*)\](?:\([^)]*\)|\[[^\]]*\])/g, "$1");
    // Again until nothing changes: removing one tag can leave another.
    let before;
    do {
        before = text;
        text = text.replace(/<\/?[A-Za-z][^>]*>/g, "");
    } while (text !== before);
    return text
        .replace(/(^|[^\p{L}\p{N}])(_{1,3})(?=\S)(.*?\S)\2(?![\p{L}\p{N}])/gu, "$1$3")
        .replace(/\u0000(\d+)\u0000/g, (_, n) => code[n])
        .toLowerCase()
        .replace(/[^\p{L}\p{M}\p{N}\p{Pc} -]/gu, "")
        .replace(/ /g, "-");
}

function checkLinks(path, documents) {
    const { visible, prose } = markdown(path);
    const lineAt = index => prose.slice(0, index).split("\n").length;
    const check = (index, target) => {
        const problem = broken(path, target, documents);
        if (problem === undefined) return;
        links++;
        if (problem) report(path, lineAt(index), `broken link "${target}": ${problem}`);
    };

    // [text](target "title") and ![alt](target): from each "](", with a "[" before it in the same paragraph.
    for (let at = prose.indexOf("]("); at >= 0; at = prose.indexOf("](", at + 2)) {
        let depth = 0, open = at;
        while (--open >= 0 && !(prose[open] === "\n" && prose[open - 1] === "\n")) {
            if (prose[open] === "]") depth++;
            else if (prose[open] === "[" && depth-- === 0) break;
        }
        if (open < 0 || prose[open] !== "[" || prose[open - 1] === "\\" || prose[at - 1] === "\\") continue;
        const rest = /^\s*(<[^<>\n]*>|(?:[^\s()]|\((?:[^\s()]|\([^\s()]*\))*\))*)(?:\s+(?:"[^"]*"|'[^']*'|\([^()]*\)))?\s*\)/.exec(prose.slice(at + 2));
        if (rest) check(at, rest[1].replace(/^<|>$/g, ""));
    }
    const labels = new Set();
    const label = text => text.trim().replace(/\s+/g, " ").toLowerCase();
    for (const match of prose.matchAll(/^ {0,3}\[((?:[^\[\]\\\n]|\\.)+)\]:[ \t]*(<[^<>\n]*>|\S+)/gm)) {
        if (match[1].startsWith("^")) continue;
        labels.add(label(visible.slice(match.index, match.index + match[0].length).replace(/^ *\[/, "").split("]:")[0]));
        check(match.index, match[2].replace(/^<|>$/g, ""));
    }
    // [text][label] and [label][]
    for (const match of prose.matchAll(/(?<![\p{L}\p{N}_\\\]])\[((?:[^\[\]\\]|\\.)*)\]\[((?:[^\[\]\\\n]|\\.)*)\]/gu)) {
        const second = match.index + match[1].length + 3;
        const name = match[2] ? visible.slice(second, second + match[2].length) : visible.slice(match.index + 1, match.index + 1 + match[1].length);
        if (!name.startsWith("^") && !labels.has(label(name))) report(path, lineAt(match.index), `no definition for the link label "[${label(name)}]"`);
    }
    for (const match of prose.matchAll(/<(?:a|img|source)\b[^<>]*?\s(?:href|src|srcset)\s*=\s*["']([^"']*)["']/gi)) check(match.index, match[1]);
}

// undefined: not a link of this repository. "": it resolves. Otherwise what is wrong.
function broken(from, target, documents) {
    if (target === "" || /^(?:[a-z][a-z0-9+.-]+:|\/\/)/i.test(target)) return undefined;
    const [, address, query = "", fragment] = /^([^?#]*)(\?[^#]*)?(?:#(.*))?$/s.exec(target);
    let file, anchor;
    try {
        file = decodeURIComponent(address);
        anchor = fragment && decodeURIComponent(fragment);
    } catch {
        return "it is not correctly URL-encoded";
    }
    let path = from;
    if (file !== "") {
        // A leading slash means the root of the repository, as on GitHub.
        path = posix.normalize(file.startsWith("/") ? `.${file}` : posix.join(posix.dirname(from), file));
        if (path === ".." || path.startsWith("../")) return "it points outside the repository";
        const folder = path.endsWith("/");
        path = path.replace(/\/$/, "").replace(/^\.$/, "");
        if (folder ? !folders.has(path) : !folders.has(path) && !files.has(path)) return "git lists no such file or folder (case counts)";
    }
    if (!anchor || !path.endsWith(".md") || !files.has(path) || query.includes("plain=1")) return "";
    if (!documents.has(path)) documents.set(path, anchors(path));
    return documents.get(path).has(anchor) ? "" : `${path} has no heading or anchor "#${anchor}"`;
}
