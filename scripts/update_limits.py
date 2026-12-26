#!/usr/bin/env python3
"""
MAGI Neural Quota Collector -> limits.json
Collects live quota telemetry for:
  - Gemini / Antigravity (official `agy -p "/usage" --output-format json`)
  - Claude (Antigravity 3P pool via `agy` or local `~/.claude/projects/` logs)
  - ChatGPT / Codex (local `~/.codex/sessions/` rate_limits snapshots)
Combines live probes with config.json schedules and manual overrides.

Usage:
  python scripts/update_limits.py
  python scripts/update_limits.py --watch
  python scripts/update_limits.py --set claude 65 --sub 80 --reset 2h45m
"""

from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import time
from datetime import datetime, timedelta, timezone
from pathlib import Path
from typing import Any

ROOT_DIR = Path(__file__).resolve().parent.parent
CONFIG_PATH = ROOT_DIR / "config.json"
LIMITS_PATH = ROOT_DIR / "limits.json"


def utc_now() -> datetime:
    return datetime.now(timezone.utc)


def iso_utc(dt: datetime) -> str:
    return dt.astimezone(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def parse_iso(val: str | None) -> datetime | None:
    if not val:
        return None
    try:
        s = val.strip().replace("Z", "+00:00")
        dt = datetime.fromisoformat(s)
        if dt.tzinfo is None:
            dt = dt.replace(tzinfo=timezone.utc)
        return dt.astimezone(timezone.utc)
    except Exception:
        return None


def parse_duration(expr: str) -> timedelta:
    total = 0
    for amount, unit in re.findall(r"(\d+)\s*([dhmsDHMS])", expr):
        n = int(amount)
        u = unit.lower()
        if u == "d":
            total += n * 86400
        elif u == "h":
            total += n * 3600
        elif u == "m":
            total += n * 60
        elif u == "s":
            total += n
    if total == 0 and expr.isdigit():
        total = int(expr) * 60
    return timedelta(seconds=total)


def clamp_pct(v: float | int) -> int:
    return max(0, min(100, int(round(float(v)))))


def load_json(path: Path) -> dict[str, Any]:
    if not path.exists():
        return {}
    try:
        return json.loads(path.read_text(encoding="utf-8-sig"))
    except Exception:
        return {}


def save_json_atomic(path: Path, data: dict[str, Any]) -> None:
    tmp = path.with_suffix(path.suffix + ".tmp")
    tmp.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    os.replace(tmp, path)


# ---------------------------------------------------------------------------
# Live Telemetry Probes
# ---------------------------------------------------------------------------

def probe_antigravity_cli() -> dict[str, dict[str, Any]]:
    """
    Query official Antigravity CLI (`agy -p "/usage" --output-format json`)
    for both Gemini Models and Claude/GPT (3P) quota pools.
    """
    agy_bin = shutil.which("agy")
    if not agy_bin:
        cand = Path.home() / "AppData" / "Local" / "agy" / "bin" / "agy.exe"
        if cand.exists():
            agy_bin = str(cand)
    if not agy_bin:
        return {}

    try:
        res = subprocess.run(
            [agy_bin, "-p", "/usage", "--output-format", "json", "--print-timeout", "30s"],
            stdin=subprocess.DEVNULL,
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="ignore",
            timeout=45,
        )
        if res.returncode != 0 or not res.stdout.strip():
            return {}

        # Extract JSON object from stdout
        raw = res.stdout.strip()
        start = raw.find("{")
        if start < 0:
            return {}
        obj = json.loads(raw[start:])
        groups = obj.get("command", {}).get("data", {}).get("groups", [])
        if not isinstance(groups, list):
            return {}

        out: dict[str, dict[str, Any]] = {}
        for grp in groups:
            gname = str(grp.get("name", "")).lower()
            buckets = grp.get("buckets", [])
            if not isinstance(buckets, list):
                continue

            b_5h = next((b for b in buckets if b.get("window") == "5h"), None)
            b_wk = next((b for b in buckets if b.get("window") == "weekly"), None)

            wk_pct = clamp_pct(float(b_wk.get("remaining_fraction", 1.0)) * 100.0) if b_wk else None
            wk_rst = b_wk.get("reset_time") if b_wk else None

            if b_5h and b_5h.get("disabled"):
                # When weekly limit is hit, Antigravity marks 5h disabled -> reflect 0% if weekly is 0%
                h5_pct = 0 if (wk_pct is not None and wk_pct == 0) else None
                h5_rst = wk_rst
            elif b_5h:
                h5_pct = clamp_pct(float(b_5h.get("remaining_fraction", 1.0)) * 100.0)
                h5_rst = b_5h.get("reset_time")
            else:
                h5_pct = None
                h5_rst = None

            entry = {
                "source": "antigravity-cli",
                "primary_pct": h5_pct,
                "secondary_pct": wk_pct,
                "primary_reset_at": h5_rst,
                "secondary_reset_at": wk_rst,
                "note": "AGY LIVE",
            }
            if "gemini" in gname:
                out["gemini"] = entry
            elif "claude" in gname or "3p" in gname or "gpt" in gname:
                out["claude_agy"] = entry
        return out
    except Exception:
        return {}


def probe_claude_local(cfg: dict[str, Any]) -> dict[str, Any] | None:
    projects_dir = Path.home() / ".claude" / "projects"
    if not projects_dir.exists():
        return None

    now = utc_now()
    cutoff_5h = now - timedelta(hours=5)
    cutoff_7d = now - timedelta(days=7)

    tokens_5h = 0
    tokens_7d = 0
    oldest_in_5h: datetime | None = None
    found_any = False

    jsonl_files = sorted(
        projects_dir.rglob("*.jsonl"),
        key=lambda p: p.stat().st_mtime if p.exists() else 0,
        reverse=True,
    )[:40]

    for fp in jsonl_files:
        try:
            mtime = datetime.fromtimestamp(fp.stat().st_mtime, tz=timezone.utc)
            if mtime < cutoff_7d:
                continue
            with fp.open("r", encoding="utf-8", errors="ignore") as f:
                for line in f:
                    if '"usage"' not in line:
                        continue
                    try:
                        obj = json.loads(line)
                    except Exception:
                        continue
                    ts = parse_iso(obj.get("timestamp"))
                    if not ts or ts < cutoff_7d:
                        continue
                    msg = obj.get("message") if isinstance(obj.get("message"), dict) else obj
                    usage = msg.get("usage") if isinstance(msg, dict) else None
                    if not isinstance(usage, dict):
                        continue
                    toks = (
                        int(usage.get("input_tokens", 0) or 0)
                        + int(usage.get("output_tokens", 0) or 0)
                        + int(usage.get("cache_creation_input_tokens", 0) or 0)
                    )
                    if toks <= 0:
                        continue
                    found_any = True
                    tokens_7d += toks
                    if ts >= cutoff_5h:
                        tokens_5h += toks
                        if oldest_in_5h is None or ts < oldest_in_5h:
                            oldest_in_5h = ts
        except Exception:
            continue

    if not found_any:
        return None

    budget_5h = int(cfg.get("primary", {}).get("budget_tokens_5h", 5_000_000))
    budget_7d = int(cfg.get("secondary", {}).get("budget_tokens_7d", 35_000_000))
    rem_5h = clamp_pct(100.0 * (1.0 - tokens_5h / max(1, budget_5h)))
    rem_7d = clamp_pct(100.0 * (1.0 - tokens_7d / max(1, budget_7d)))
    reset_5h = iso_utc(oldest_in_5h + timedelta(hours=5)) if oldest_in_5h else None

    return {
        "source": "claude-local-logs",
        "primary_pct": rem_5h,
        "secondary_pct": rem_7d,
        "primary_reset_at": reset_5h,
        "note": f"5H: {tokens_5h // 1000}K TOK",
    }


def classify_window(window_minutes: int | None, default_kind: str = "5h") -> tuple[str, str, str]:
    """Return (window_kind, short_label, full_label) from window duration in minutes."""
    if not window_minutes or window_minutes <= 0:
        if default_kind == "weekly":
            return "weekly", "WK", "WEEKLY LIMIT"
        if default_kind == "monthly":
            return "monthly", "MO", "MONTHLY LIMIT"
        return "5h", "5H", "5H LIMIT"
    if window_minutes >= 20000:
        return "monthly", "MO", "MONTHLY LIMIT"
    if window_minutes >= 5000:
        return "weekly", "WK", "WEEKLY LIMIT"
    if window_minutes >= 1200:
        return "daily", "24H", "DAILY LIMIT"
    hours = max(1, round(window_minutes / 60))
    return "5h", f"{hours}H", f"{hours}H LIMIT"


def probe_codex_local() -> dict[str, Any] | None:
    sessions_dir = Path.home() / ".codex" / "sessions"
    if not sessions_dir.exists():
        return None

    now = utc_now()
    all_files = list(sessions_dir.rglob("*.jsonl"))
    if not all_files:
        return None

    # Combine top recently modified AND top newest-by-path/filename files so opening an old chat
    # (which bumps its file mtime) can never shadow a newer session's rate_limits event.
    by_mtime = sorted(all_files, key=lambda p: p.stat().st_mtime if p.exists() else 0, reverse=True)[:25]
    by_name = sorted(all_files, key=lambda p: p.name, reverse=True)[:25]
    candidates = list(dict.fromkeys(by_mtime + by_name))

    best_key: tuple[datetime, float] | None = None
    best_result: dict[str, Any] | None = None

    for fp in candidates:
        try:
            lines = fp.read_text(encoding="utf-8", errors="ignore").splitlines()
            for line in reversed(lines):
                if "rate_limits" not in line:
                    continue
                try:
                    obj = json.loads(line)
                except Exception:
                    continue
                payload = obj.get("payload") if isinstance(obj.get("payload"), dict) else obj
                rl = payload.get("rate_limits") if isinstance(payload, dict) else None
                if not isinstance(rl, dict):
                    continue
                pri = rl.get("primary") if isinstance(rl.get("primary"), dict) else None
                sec = rl.get("secondary") if isinstance(rl.get("secondary"), dict) else None
                pri_used = pri.get("used_percent") if pri else None
                sec_used = sec.get("used_percent") if sec else None
                if pri_used is None and sec_used is None:
                    continue

                ev_ts = parse_iso(obj.get("timestamp")) or datetime.fromtimestamp(fp.stat().st_mtime, tz=timezone.utc)
                pri_used_num = float(pri_used) if pri_used is not None else -1.0
                cand_key = (ev_ts, pri_used_num)
                if best_key is not None and cand_key <= best_key:
                    break

                pri_reset = None
                pri_win = int(pri.get("window_minutes") or 0) if pri else 0
                eff_pri_used = pri_used
                if pri and pri.get("resets_at"):
                    dt = datetime.fromtimestamp(int(pri["resets_at"]), tz=timezone.utc)
                    pri_reset = iso_utc(dt)
                    if dt <= now:
                        eff_pri_used = 0

                sec_reset = None
                sec_win = int(sec.get("window_minutes") or 0) if sec else 0
                eff_sec_used = sec_used
                if sec and sec.get("resets_at"):
                    dt = datetime.fromtimestamp(int(sec["resets_at"]), tz=timezone.utc)
                    sec_reset = iso_utc(dt)
                    if dt <= now:
                        eff_sec_used = 0

                pri_kind, pri_short, pri_lbl = classify_window(pri_win, "5h")
                sec_kind, sec_short, sec_lbl = classify_window(sec_win, "weekly") if sec else (None, None, None)

                best_key = cand_key
                best_result = {
                    "source": "codex-cli-session",
                    "primary_pct": clamp_pct(100 - float(eff_pri_used)) if eff_pri_used is not None else None,
                    "secondary_pct": clamp_pct(100 - float(eff_sec_used)) if eff_sec_used is not None else None,
                    "primary_reset_at": pri_reset,
                    "secondary_reset_at": sec_reset,
                    "primary_kind": pri_kind,
                    "primary_short": pri_short,
                    "primary_label": pri_lbl,
                    "has_secondary": sec is not None and eff_sec_used is not None,
                    "secondary_kind": sec_kind,
                    "secondary_short": sec_short,
                    "secondary_label": sec_lbl,
                    "note": "CODEX LIVE",
                }
                break
        except Exception:
            continue
    return best_result


def classify_status(pct: int, enabled: bool) -> tuple[str, str]:
    if not enabled:
        return "standby", "待機"
    if pct <= 0:
        return "exhausted", "限界"
    if pct < 20:
        return "caution", "警戒"
    return "nominal", "承認"


def probe_claude_app(cfg: dict[str, Any]) -> dict[str, Any] | None:
    """
    Probe local Claude Code (~/.claude) or Claude Desktop (%APPDATA%/Claude) usage/quota data.
    """
    # 1. Optional custom/extension quota cache in ~/.claude/quota_cache.json
    cache_path = Path.home() / ".claude" / "quota_cache.json"
    if cache_path.exists():
        data = load_json(cache_path)
        if "primary_pct" in data:
            return {
                "source": "claude-app-cache",
                "primary_pct": clamp_pct(data["primary_pct"]),
                "secondary_pct": clamp_pct(data.get("secondary_pct", data["primary_pct"])),
                "primary_reset_at": data.get("primary_reset_at") or data.get("reset_at"),
                "secondary_reset_at": data.get("secondary_reset_at"),
                "note": "CLAUDE CACHE",
            }

    # 2. Claude Code CLI session logs (~/.claude/projects/**/*.jsonl)
    res = probe_claude_local(cfg)
    if res:
        return res

    # 3. Claude Desktop (%APPDATA%/Claude) logs/state (if installed)
    appdata = os.environ.get("APPDATA")
    if appdata:
        claude_desktop_dir = Path(appdata) / "Claude"
        if claude_desktop_dir.exists():
            # Check for any exported/cached quota json in Claude Desktop dir
            qfile = claude_desktop_dir / "quota_cache.json"
            if qfile.exists():
                data = load_json(qfile)
                if "primary_pct" in data:
                    return {
                        "source": "claude-desktop",
                        "primary_pct": clamp_pct(data["primary_pct"]),
                        "secondary_pct": clamp_pct(data.get("secondary_pct", data["primary_pct"])),
                        "primary_reset_at": data.get("primary_reset_at") or data.get("reset_at"),
                        "secondary_reset_at": data.get("secondary_reset_at"),
                        "note": "CLAUDE DESKTOP",
                    }
    return None


def build_limits(config: dict[str, Any], prev_limits: dict[str, Any]) -> dict[str, Any]:
    now = utc_now()
    auto_detect = bool(config.get("auto_detect_local_cli", True))
    prev_map = {p.get("id"): p for p in prev_limits.get("providers", []) if isinstance(p, dict)}
    providers_cfg: dict[str, Any] = config.get("providers", {})

    # Only call Antigravity CLI if at least one enabled provider needs it
    needs_agy = False
    if auto_detect:
        for pid in ("codex", "claude", "gemini"):
            pcfg = providers_cfg.get(pid, {})
            if not pcfg.get("enabled", True):
                continue
            src = str(pcfg.get("source") or pcfg.get("mode") or "auto").lower()
            if src in ("auto", "antigravity_gemini", "antigravity_3p"):
                needs_agy = True
                break

    agy_data = probe_antigravity_cli() if needs_agy else {}

    out_providers: list[dict[str, Any]] = []
    for pid in ("codex", "claude", "gemini"):
        pcfg = providers_cfg.get(pid, {})
        enabled = bool(pcfg.get("enabled", True))
        req_source = str(pcfg.get("source") or pcfg.get("mode") or "auto").lower()
        prev = prev_map.get(pid, {})

        pri_cfg = pcfg.get("primary", {})
        sec_cfg = pcfg.get("secondary", {})

        pri_pct = clamp_pct(pri_cfg.get("remaining_pct", 100))
        sec_pct: int | None = clamp_pct(sec_cfg.get("remaining_pct", 100))
        pri_reset = pri_cfg.get("reset_at") or (prev.get("primary", {}).get("reset_at") if isinstance(prev.get("primary"), dict) else None)
        sec_reset = sec_cfg.get("reset_at") or (prev.get("secondary", {}).get("reset_at") if isinstance(prev.get("secondary"), dict) else None)
        pri_kind, pri_short, pri_label = "5h", pri_cfg.get("short_label", "5H"), pri_cfg.get("label", "5H")
        sec_kind, sec_short, sec_label = "weekly", sec_cfg.get("short_label", "WK"), sec_cfg.get("label", "WEEKLY")
        has_secondary = True
        source = "manual"
        note = "MANUAL"

        if enabled and auto_detect and req_source != "manual":
            probed = None
            if req_source == "antigravity_gemini":
                probed = agy_data.get("gemini")
            elif req_source == "antigravity_3p":
                probed = agy_data.get("claude_agy")
            elif req_source == "claude_app":
                probed = probe_claude_app(pcfg)
                if not probed:
                    source = "claude-app-missing"
                    note = "CLAUDE APP NOT FOUND"
            elif req_source == "codex_cli":
                probed = probe_codex_local()
                if not probed:
                    source = "codex-cli-missing"
                    note = "CODEX CLI NOT FOUND"
            else:
                if pid == "gemini":
                    probed = agy_data.get("gemini")
                elif pid == "claude":
                    probed = probe_claude_app(pcfg) or agy_data.get("claude_agy")
                elif pid == "codex":
                    probed = probe_codex_local() or agy_data.get("claude_agy")

            if probed:
                source = probed["source"]
                note = probed.get("note", "AUTO")
                if probed.get("primary_pct") is not None:
                    pri_pct = probed["primary_pct"]
                if probed.get("primary_reset_at"):
                    pri_reset = probed["primary_reset_at"]
                if probed.get("primary_kind"):
                    pri_kind = probed["primary_kind"]
                if probed.get("primary_short"):
                    pri_short = probed["primary_short"]
                if probed.get("primary_label"):
                    pri_label = probed["primary_label"]

                if probed.get("has_secondary") is False:
                    has_secondary = False
                    sec_pct = None
                    sec_reset = None
                else:
                    if probed.get("secondary_pct") is not None:
                        sec_pct = probed["secondary_pct"]
                    if probed.get("secondary_reset_at"):
                        sec_reset = probed["secondary_reset_at"]
                    if probed.get("secondary_kind"):
                        sec_kind = probed["secondary_kind"]
                    if probed.get("secondary_short"):
                        sec_short = probed["secondary_short"]
                    if probed.get("secondary_label"):
                        sec_label = probed["secondary_label"]

        # Effective headline percentage according to user's priority setting ("min" | "5h" | "weekly")
        prio = str(config.get("headline_priority", "min")).lower()
        if not enabled:
            effective_pct = 0
        elif not has_secondary or sec_pct is None:
            # Provider has only one real quota window (e.g. Codex Free Monthly) — never fabricate a fake 100%!
            effective_pct = pri_pct
        elif prio == "5h":
            effective_pct = pri_pct if pri_kind == "5h" else (sec_pct if sec_kind == "5h" else pri_pct)
        elif prio in ("weekly", "monthly"):
            effective_pct = sec_pct if sec_kind in ("weekly", "monthly") else (pri_pct if pri_kind in ("weekly", "monthly") else sec_pct)
        else:
            effective_pct = min(pri_pct, sec_pct)
        status, status_jp = classify_status(effective_pct, enabled)

        out_providers.append({
            "id": pid,
            "display_name": pcfg.get("display_name", pcfg.get("node_id", pid.upper())),
            "node_id": pcfg.get("node_id", pid.upper()),
            "subtitle": pcfg.get("subtitle", ""),
            "enabled": enabled,
            "source": source,
            "note": note,
            "remaining_pct": effective_pct,
            "status": status,
            "status_jp": status_jp,
            "primary": {
                "label": pri_label,
                "short_label": pri_short,
                "window_kind": pri_kind,
                "remaining_pct": pri_pct,
                "reset_at": pri_reset,
            },
            "secondary": {
                "label": sec_label,
                "short_label": sec_short,
                "window_kind": sec_kind,
                "remaining_pct": sec_pct,
                "reset_at": sec_reset,
            } if (has_secondary and sec_pct is not None) else None,
        })

    active = [p for p in out_providers if p["enabled"]]
    if not active:
        overall_status, overall_jp, avg_pct = "standby", "待機中", 0
    else:
        avg_pct = clamp_pct(sum(p["remaining_pct"] for p in active) / len(active))
        min_pct = min(p["remaining_pct"] for p in active)
        ok_count = sum(1 for p in active if p["remaining_pct"] >= 20)
        # MAGI majority vote: >= 2/3 nodes healthy -> 承認, 1/3 -> 審議中, 0/3 -> 否決
        if ok_count >= 2:
            overall_status, overall_jp = "nominal", "承認"
        elif ok_count == 1:
            overall_status, overall_jp = "caution", "審議中"
        else:
            overall_status, overall_jp = "exhausted", "否決"

    popups_cfg = config.get("popups", {}) if isinstance(config.get("popups"), dict) else {}
    return {
        "schema_version": 4,
        "updated_at": iso_utc(now),
        "poll_interval_seconds": int(config.get("poll_interval_seconds", 120)),
        "ui": {
            "theme": config.get("theme", "nerv"),
            "headline_priority": str(config.get("headline_priority", "min")).lower(),
            "fx_enabled": bool(config.get("fx_enabled", True)),
            "magi_scale": float(config.get("magi_scale", 0.92)),
            "hex_background": bool(config.get("hex_background", False)),
            "hex_opacity": float(config.get("hex_opacity", 0.55)),
            "hex_density": float(config.get("hex_density", 0.45)),
            "hazard_stripes": bool(config.get("hazard_stripes", True)),
            "taskbar_offset_px": int(config.get("taskbar_offset_px", -1)),
            "vertical_kanji": bool(config.get("vertical_kanji", True)),
            "vertical_kanji_opacity": float(config.get("vertical_kanji_opacity", 0.55)),
            "popups": {
                "enabled": bool(popups_cfg.get("enabled", True)),
                "interval_seconds": int(popups_cfg.get("interval_seconds", 22)),
                "duration_seconds": int(popups_cfg.get("duration_seconds", 8)),
                "scale": float(popups_cfg.get("scale", 0.82)),
                "show_timer": bool(popups_cfg.get("show_timer", True)),
                "show_now_playing": bool(popups_cfg.get("show_now_playing", True)),
                "show_telemetry": bool(popups_cfg.get("show_telemetry", True)),
                "show_captions": bool(popups_cfg.get("show_captions", True)),
                "show_phase_scope": bool(popups_cfg.get("show_phase_scope", True)),
                "show_at_field": bool(popups_cfg.get("show_at_field", True)),
                "show_offset_strips": bool(popups_cfg.get("show_offset_strips", True)),
                "show_tactical_table": bool(popups_cfg.get("show_tactical_table", True)),
            },
        },
        "overall": {
            "status": overall_status,
            "status_jp": overall_jp,
            "avg_remaining_pct": avg_pct,
        },
        "providers": out_providers,
    }


def apply_cli_override(config: dict[str, Any], provider_id: str, pct: int, sub_pct: int | None, reset_expr: str | None) -> None:
    providers = config.setdefault("providers", {})
    if provider_id not in providers:
        raise SystemExit(f"Unknown provider '{provider_id}'. Choose from: claude, codex, gemini")
    p = providers[provider_id]
    p["mode"] = "manual"
    p.setdefault("primary", {})["remaining_pct"] = clamp_pct(pct)
    if sub_pct is not None:
        p.setdefault("secondary", {})["remaining_pct"] = clamp_pct(sub_pct)
    if reset_expr:
        delta = parse_duration(reset_expr)
        if delta.total_seconds() > 0:
            p["primary"]["reset_at"] = iso_utc(utc_now() + delta)
    save_json_atomic(CONFIG_PATH, config)


def main() -> int:
    parser = argparse.ArgumentParser(description="MAGI Neural Quota Collector -> limits.json")
    parser.add_argument("--watch", action="store_true", help="Continuously update limits.json")
    parser.add_argument("--set", nargs=2, metavar=("PROVIDER", "PCT"), help="Manually set provider primary remaining %%")
    parser.add_argument("--sub", type=int, default=None, help="Optional secondary quota remaining %%")
    parser.add_argument("--reset", type=str, default=None, help="Optional reset countdown (e.g. 2h30m)")
    args = parser.parse_args()

    config = load_json(CONFIG_PATH)
    if not config:
        print(f"Error: {CONFIG_PATH} not found or invalid.", file=sys.stderr)
        return 1

    if args.set:
        pid, pct_str = args.set
        apply_cli_override(config, pid.lower(), int(pct_str), args.sub, args.reset)

    def run_once() -> int:
        cfg = load_json(CONFIG_PATH)
        prev = load_json(LIMITS_PATH)
        result = build_limits(cfg, prev)
        save_json_atomic(LIMITS_PATH, result)
        return int(cfg.get("poll_interval_seconds", 120))

    if not args.watch:
        run_once()
        print(f"[MAGI] Updated {LIMITS_PATH}")
        return 0

    try:
        while True:
            interval = max(15, run_once())
            time.sleep(interval)
    except KeyboardInterrupt:
        return 0


if __name__ == "__main__":
    raise SystemExit(main())
