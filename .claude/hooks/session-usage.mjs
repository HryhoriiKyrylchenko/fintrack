// SessionEnd hook (registered in .claude/settings.local.json, so it runs only on machines that opt in):
// measures the session that just ended with the token-usage skill's script and appends one JSON line to
// .claude/metrics/sessions.jsonl (ignored by git). The skill `token-usage` reads that log.
//
// Claude Code gives a SessionEnd hook little time, so the hook only starts a detached worker and returns.
// Reads local transcripts only; writes counts, never transcript text. No npm package.

import { spawn, execFileSync } from "node:child_process";
import { appendFileSync, mkdirSync, readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const repoRoot = join(here, "..", "..");
const script = join(repoRoot, ".claude", "skills", "token-usage", "scripts", "token-usage.mjs");
const log = join(repoRoot, ".claude", "metrics", "sessions.jsonl");

if (process.argv[2] === "--worker") {
    measure(process.argv[3], process.argv[4]);
} else {
    let input = {};
    try { input = JSON.parse(readFileSync(0, "utf8")); } catch { /* no input: nothing to measure */ }
    if (input.transcript_path) {
        spawn(process.execPath, [fileURLToPath(import.meta.url), "--worker", input.transcript_path, input.reason ?? ""],
            { detached: true, stdio: "ignore", windowsHide: true, cwd: repoRoot }).unref();
    }
}

function measure(transcript, reason) {
    try {
        const line = execFileSync(process.execPath, [script, "--session", transcript, "--json"], { cwd: repoRoot, encoding: "utf8" }).trim();
        const record = JSON.parse(line);
        if (record.total.turns === 0) return;
        record.endReason = reason;
        mkdirSync(dirname(log), { recursive: true });
        appendFileSync(log, JSON.stringify(record) + "\n");
    } catch {
        // A measurement must never disturb Claude Code; a missing line is noticed when the skill reads the log.
    }
}
