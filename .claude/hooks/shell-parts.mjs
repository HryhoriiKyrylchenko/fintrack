// Splits a Bash or PowerShell command into the commands it runs. Shared by bash-guard.mjs and gate.mjs.
// Only as much shell grammar as these hooks need. Test: node .claude/hooks/test-hooks.mjs. No npm package.

// The start of a git or gh command: a keyword or variables before it, a path, quotes, or $GH.
const gitStart = /^\s*(?:(?:then|do|else|if|while|until|time|!)\s+|\w+=(?:"[^"]*"|'[^']*'|[^\s"']*)\s+)*(?:"(?:[^"]*[/\\])?(?:git|gh)(?:\.exe)?"|'(?:[^']*[/\\])?(?:git|gh)(?:\.exe)?'|"?\$\{?(?:git|gh)\}?"?|(?:[^\s"']*[/\\])?(?:git|gh)(?:\.exe)?)(?=\s|$)/i;
// What may stand before git in gitCommands only: a PowerShell assignment or cast, and commands that run another one.
// keepOthers must not use it: it takes text out of the database check of bash-guard.mjs, so it stays narrow.
const wrapper = /^\s*(?:(?:\[[\w.]+\]\s*)?\$[\w:]+\s*\+?=\s*|\[void\]\s*|timeout(?:\s+-\S+)*\s+\d\S*\s+|(?:env|command|nohup|exec|time|sudo|xargs)(?:\s+-\S+)*\s+|\w+=[^\s"'`]*\s+)/i;
// A shell that is given its command as a string: bash -c "...", pwsh -Command "...".
const shellString = /^\s*(?:[^\s"']*[/\\])?(?:bash|sh|pwsh|powershell)(?:\.exe)?\s[^"']{0,200}?-(?:\w{0,3}c|Command)\s+(["'])([\s\S]*)\1/i;
// Options of git itself that take the next word.
const valueOptions = new Set(["-C", "-c", "--git-dir", "--work-tree", "--namespace", "--exec-path"]);

// Every git and gh command in the text, in order: { tool, dir, args }. `dir` is git's -C. A text that cannot be
// split (an open quote) is searched word by word instead, so that nothing is missed.
export function gitCommands(text, powerShell) {
    const { parts, closed } = splitCommands(text, 0, powerShell, false);
    if (closed) return collect(parts, powerShell);
    return [...text.matchAll(/\b(git|gh)(?:\.exe)?["']?[ \t]([^;&|\n]{0,2000})/gi)].map(match => parsed(match[1].toLowerCase(), words(match[2], powerShell)));
}

function collect(parts, powerShell) {
    const found = [];
    for (const part of parts) {
        let text = part.text;
        for (let before; (before = wrapper.exec(text));) text = text.slice(before[0].length);
        const start = gitStart.exec(text);
        if (start) {
            const tool = /(git|gh)(?:\.exe)?\}?["']?$/i.exec(start[0])[1].toLowerCase();
            found.push(parsed(tool, words(text.slice(start[0].length), powerShell)));
        }
        // `...` in Bash runs its text, except between single quotes. `own` leaves out what "$(...)" and a heredoc
        // hold: the first is searched as `inner`, the second is text, most often a message.
        if (!powerShell) {
            for (const [, command] of part.own.replace(/'[^']*'/g, "''").matchAll(/(?<!\\)`([^`]{1,2000})`/g)) found.push(...gitCommands(command, false));
        }
        const inString = shellString.exec(part.text);
        if (inString) found.push(...gitCommands(inString[2], /p/i.test(inString[0].match(/pwsh|powershell/i)?.[0] ?? "")));
        for (const inner of part.inner) found.push(...collect(inner, powerShell));
    }
    return found;
}

function parsed(tool, args) {
    let dir = null, i = 0;
    while (tool === "git" && i < args.length && args[i].startsWith("-")) {
        if (args[i] === "-C") dir = args[i + 1] ?? null;
        i += valueOptions.has(args[i]) ? 2 : 1;
    }
    if (tool === "gh") args = args.filter((arg, at) => !/^(?:-R|--repo)(?:=|$)/.test(arg) && !/^(?:-R|--repo)$/.test(args[at - 1] ?? ""));
    return { tool, dir, args: args.slice(i) };
}

// The words of one command, without quotes and redirections, up to the end of its line.
function words(text, powerShell) {
    const escape = powerShell ? "`" : "\\";
    const list = [];
    let word = null, quote = null;
    const end = () => { if (word !== null) list.push(word); word = null; };
    for (let i = 0; i < text.length; i++) {
        const c = text[i];
        if (quote) {
            if (c === quote) quote = null;
            else if (c === escape && quote === "\"" && i + 1 < text.length) word += text[++i];
            else word += c;
        } else if (c === "\"" || c === "'") {
            quote = c;
            word ??= "";
        } else if (c === escape && i + 1 < text.length) {
            if (text[++i] !== "\n") word = (word ?? "") + text[i];
        } else if (c === "\n" || /[;|&)]/.test(c)) {
            break;
        } else if (/\s/.test(c)) {
            end();
        } else {
            word = (word ?? "") + c;
        }
    }
    end();
    return list.filter((w, i) => !/^\d*[<>]/.test(w) && !/^\d*[<>]{1,2}$/.test(list[i - 1] ?? ""));
}

export function keepOthers(parts) {
    return parts.map(part => gitStart.test(part.text) ? part.nested.join("\n") + "\n" : part.text).join("");
}

// Splits at ; & | newlines and brackets outside quotes. Each part keeps its text (heredoc bodies and the
// separator after it included) and what its "$(...)" run. Only as much shell grammar as this guard needs.
export function splitCommands(text, start, powerShell, nested) {
    const parts = [];
    let part, heredocs = [], depth = 0, braces = 0, i = start;
    const next = () => { part = { text: "", own: "", nested: [], inner: [], heredoc: false }; parts.push(part); };
    const take = (end, own = true) => { part.text += text.slice(i, end); if (own) part.own += text.slice(i, end); i = end; };
    const open = () => ({ parts, end: text.length, closed: false });
    next();
    while (i < text.length) {
        const c = text[i], before = i > start ? text[i - 1] : "\n";
        const hereString = powerShell && /^@(["'])[ \t]*\r?\n/.exec(text.slice(i, i + 80));
        if (hereString) {
            const end = text.indexOf(`\n${hereString[1]}@`, i + 2);
            if (end < 0) return open();
            take(end + 3);
        } else if (c === (powerShell ? "`" : "\\")) {
            take(i + 2);
        } else if (c === "'") {
            let end = i + 1;
            while (end < text.length && text[end] !== "'") end += before === "$" && !powerShell && text[end] === "\\" ? 2 : 1;
            if (end >= text.length) return open();
            take(end + 1);
        } else if (c === "\"") {
            take(i + 1);
            while (i < text.length && text[i] !== "\"") {
                if (text[i] === (powerShell ? "`" : "\\")) {
                    take(i + 2);
                } else if (text.startsWith("$(", i)) {
                    const inner = splitCommands(text, i + 2, powerShell, true);
                    if (!inner.closed) return open();
                    const commands = inner.parts.filter(p => p.text.trim());
                    // "$(cat <<'EOF' ...)" only passes text on: the usual form of a long commit message.
                    const message = commands.length === 1 && commands[0].heredoc && /^\s*cat\b/.test(commands[0].text);
                    if (!message) part.nested.push(keepOthers(inner.parts));
                    part.inner.push(inner.parts);
                    take(inner.end, false);
                } else {
                    take(i + 1);
                }
            }
            if (i >= text.length) return open();
            take(i + 1);
        } else if (c === "#" && /[\s;&|(]/.test(before)) {
            const end = text.indexOf("\n", i);
            take(end < 0 ? text.length : end);
        } else if (!powerShell && text.startsWith("<<<", i)) {
            take(i + 3);
        } else if (!powerShell && text.startsWith("<<", i)) {
            const heredoc = /^<<(-?)[ \t]*\\?(["']?)([\w.-]+)\2/.exec(text.slice(i, i + 200));
            if (heredoc) heredocs.push({ part, tabs: heredoc[1] !== "", word: heredoc[3] });
            take(i + (heredoc ? heredoc[0].length : 2));
        } else if (c === "\n") {
            take(i + 1);
            for (const heredoc of heredocs) {
                heredoc.part.heredoc = true;
                for (let done = false; !done;) {
                    if (i >= text.length) return open();
                    const lineEnd = text.indexOf("\n", i);
                    const end = lineEnd < 0 ? text.length : lineEnd;
                    const line = text.slice(i, end).replace(/\r$/, "");
                    done = (heredoc.tabs ? line.replace(/^\t+/, "") : line) === heredoc.word;
                    heredoc.part.text += text.slice(i, end + 1);
                    i = Math.min(end + 1, text.length);
                }
            }
            heredocs = [];
            next();
        } else if (nested && c === ")" && depth === 0) {
            return { parts, end: i + 1, closed: true };
        } else if (c === "{" && !/[\s;&|(]/.test(before)) {
            braces++; // stash@{0}, ${name}
            take(i + 1);
        } else if (c === "}" && braces > 0) {
            braces--;
            take(i + 1);
        } else if (/[;|(){}]/.test(c) || (c === "&" && before !== ">" && text[i + 1] !== ">")) {
            if (c === "(") depth++;
            if (c === ")") depth--;
            take(i + 1);
            next();
        } else {
            take(i + 1);
        }
    }
    return { parts, end: i, closed: !nested && heredocs.length === 0 };
}
