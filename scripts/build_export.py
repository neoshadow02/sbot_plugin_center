#!/usr/bin/env python3
"""
Deterministic Dual-Package Builder & Verifier for sbot_plugin_center (Streamer.bot v1.0.7+, schema v24).
Generates from scratch (no existing import.sb/update.sb required):
  - import.sb : Full Initial Setup (all Actions, Sub-Actions, Triggers, Commands, Timers, Queues)
  - update.sb : Safe Core-Update (ONLY Core Action with identical GUIDs; preserves user settings & Triggers)

Also writes SHA256SUMS, syncs plugin.catalog.json (version) & README.md (IMPORT_SB block),
and runs full structural, referential integrity, byte-parity, and secret/PII verification.

Usage:
  python scripts/build_export.py           # Generate import.sb, update.sb, SHA256SUMS, sync catalog & README
  python scripts/build_export.py --verify  # Verify import.sb, update.sb, SHA256SUMS, catalog, README & XAML
"""

import argparse
import base64
import gzip
import hashlib
import json
import pathlib
import re
import sys
import xml.etree.ElementTree as ET

REPO_ROOT = pathlib.Path(__file__).resolve().parent.parent
MAIN_CS_PATH = REPO_ROOT / "main.cs"
IMPORT_SB_PATH = REPO_ROOT / "import.sb"
UPDATE_SB_PATH = REPO_ROOT / "update.sb"
SHA256SUMS_PATH = REPO_ROOT / "SHA256SUMS"
README_PATH = REPO_ROOT / "README.md"
CATALOG_JSON_PATH = REPO_ROOT / "plugin.catalog.json"

DEFAULT_QUEUE_ID = "00000000-0000-0000-0000-000000000000"

# Fixed deterministic Core GUIDs (MUST remain stable across releases to prevent duplicates on re-import!)
CORE_ACTION_ID = 'f0c00001-7b4a-4e82-9a10-000000000001'
CORE_CSHARP_SUBACTION_ID = 'f0c00001-7b4a-4e82-9a10-000000000002'

PORTABLE_REFERENCES = [
    'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\mscorlib.dll',
    'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\System.dll',
    'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\System.Core.dll',
    '.\\Newtonsoft.Json.dll',
    'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\WPF\\PresentationFramework.dll',
    'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\WPF\\PresentationCore.dll',
    'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\WPF\\WindowsBase.dll',
    'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\System.Xaml.dll',
]

FORBIDDEN_SECRET_PATTERNS = [
    r"C:\\Users\\",
    r"D:\\",
    r"eyJhbGci",
    r"ghp_",
    r"github_pat_",
    r"oauth:",
    r"Bearer ",
]


def extract_script_version(main_cs_text: str) -> str:
    m = re.search(r'private\s+const\s+string\s+ScriptVersion\s*=\s*"([^"]+)"\s*;', main_cs_text)
    if not m:
        raise ValueError("Could not find ScriptVersion constant in main.cs")
    return m.group(1)


def make_core_csharp(
    name: str,
    bytecode_b64: str,
    guid: str,
    index: int = 0,
    parent_id=None,
    description=None,
    precompile: bool = True,
    delay_start: bool = False,
    save_result: bool = False,
    save_to_var=None,
    enabled: bool = True,
    weight: float = 0.0,
    extra: dict = None,
) -> dict:
    obj = {
        "name": name,
        "description": description,
        "byteCode": bytecode_b64,
        "precompile": precompile,
        "delayStart": delay_start,
        "saveResultToVariable": save_result,
        "saveToVariable": save_to_var,
        "references": list(PORTABLE_REFERENCES),
        "id": guid,
        "weight": weight,
        "type": 99999,
        "parentId": parent_id,
        "enabled": enabled,
        "index": index,
    }
    if extra:
        obj.update(extra)
    return obj


def make_exec_method(
    method: str,
    guid: str,
    index: int = 0,
    parent_id=None,
    run_on_ui_thread: bool = False,
    save_result: bool = False,
    save_to_var=None,
    enabled: bool = True,
) -> dict:
    return {
        "executeCodeId": CORE_CSHARP_SUBACTION_ID,
        "method": method,
        "runOnUiThread": run_on_ui_thread,
        "saveResultToVariable": save_result,
        "saveToVariable": save_to_var,
        "id": guid,
        "weight": 0.0,
        "type": 99998,
        "parentId": parent_id,
        "enabled": enabled,
        "index": index,
    }


def make_comment(value: str, color: str, guid: str, index: int = 0, parent_id=None, enabled: bool = True) -> dict:
    return {
        "value": value,
        "color": color,
        "id": guid,
        "weight": 0.0,
        "type": 1009,
        "parentId": parent_id,
        "enabled": enabled,
        "index": index,
    }


def make_set_arg(
    var_name: str,
    value,
    guid: str,
    index: int = 0,
    auto_type: bool = False,
    parent_id=None,
    enabled: bool = True,
) -> dict:
    return {
        "variableName": var_name,
        "value": value,
        "autoType": auto_type,
        "id": guid,
        "weight": 0.0,
        "type": 123,
        "parentId": parent_id,
        "enabled": enabled,
        "index": index,
    }


def make_run_action(
    action_id: str,
    guid: str,
    index: int = 0,
    run_immediately: bool = True,
    parent_id=None,
    enabled: bool = True,
) -> dict:
    return {
        "actionId": action_id,
        "runImmedately": run_immediately,  # Exact Streamer.bot JSON key
        "id": guid,
        "weight": 0.0,
        "type": 4,
        "parentId": parent_id,
        "enabled": enabled,
        "index": index,
    }


def make_group(
    name: str,
    color: str,
    guid: str,
    index: int,
    sub_actions: list,
    random: bool = False,
    parent_id=None,
    enabled: bool = True,
) -> dict:
    return {
        "name": name,
        "color": color,
        "random": random,
        "subActions": sub_actions,
        "id": guid,
        "weight": 0.0,
        "type": 99900,
        "parentId": parent_id,
        "enabled": enabled,
        "index": index,
    }


def make_action(
    action_id: str,
    name: str,
    group: str,
    sub_actions: list,
    triggers: list = None,
    queue_id: str = DEFAULT_QUEUE_ID,
    enabled: bool = True,
    exclude_from_history: bool = False,
    exclude_from_pending: bool = False,
    always_run: bool = False,
    random_action: bool = False,
    concurrent: bool = False,
    collapsed_groups: list = None,
) -> dict:
    return {
        "id": action_id,
        "queue": queue_id,
        "enabled": enabled,
        "excludeFromHistory": exclude_from_history,
        "excludeFromPending": exclude_from_pending,
        "name": name,
        "group": group,
        "alwaysRun": always_run,
        "randomAction": random_action,
        "concurrent": concurrent,
        "triggers": triggers if triggers is not None else [],
        "subActions": sub_actions,
        "collapsedGroups": collapsed_groups if collapsed_groups is not None else [],
    }


def make_command(
    cmd_id: str,
    command_text: str,
    group: str,
    name: str = None,
    enabled: bool = True,
    include: bool = False,
    mode: int = 0,
    regex_explicit_capture: bool = False,
    location: int = 0,
    ignore_bot_account: bool = True,
    ignore_internal: bool = True,
    sources: int = 3,
    persist_counter: bool = False,
    persist_user_counter: bool = False,
    case_sensitive: bool = False,
    global_cooldown: int = 0,
    user_cooldown: int = 0,
    grant_type: int = 0,
    permitted_users: list = None,
    permitted_groups: list = None,
    ui_command: str = None,
) -> dict:
    return {
        "id": cmd_id,
        "name": name if name is not None else command_text.splitlines()[0],
        "enabled": enabled,
        "include": include,
        "mode": mode,
        "command": command_text,
        "regexExplicitCapture": regex_explicit_capture,
        "location": location,
        "ignoreBotAccount": ignore_bot_account,
        "ignoreInternal": ignore_internal,
        "sources": sources,
        "persistCounter": persist_counter,
        "persistUserCounter": persist_user_counter,
        "caseSensitive": case_sensitive,
        "globalCooldown": global_cooldown,
        "userCooldown": user_cooldown,
        "group": group,
        "grantType": grant_type,
        "permittedUsers": permitted_users if permitted_users is not None else [],
        "permittedGroups": permitted_groups if permitted_groups is not None else [],
        "_uiIwwMNAAL8h4D3YWTFGiJcGDYdb": ui_command if ui_command is not None else command_text,
    }


def make_command_trigger(cmd_id: str, trig_id: str, enabled: bool = True, exclusions: list = None) -> dict:
    return {
        "commandId": cmd_id,
        "id": trig_id,
        "type": 401,
        "enabled": enabled,
        "exclusions": exclusions if exclusions is not None else [],
    }


def make_timer_trigger(timer_id: str, trig_id: str, enabled: bool = True, exclusions: list = None) -> dict:
    return {
        "timerId": timer_id,
        "id": trig_id,
        "type": 701,
        "enabled": enabled,
        "exclusions": exclusions if exclusions is not None else [],
    }


def make_test_trigger(
    trig_id: str,
    variables: dict = None,
    include_variables: bool = True,
    enabled: bool = True,
    exclusions: list = None,
) -> dict:
    obj = {}
    if include_variables:
        obj["variables"] = variables if variables is not None else {}
    obj["id"] = trig_id
    obj["type"] = 702
    obj["enabled"] = enabled
    obj["exclusions"] = exclusions if exclusions is not None else []
    return obj


def make_timer(
    timer_id: str,
    name: str,
    interval: int,
    repeat: bool = True,
    enabled: bool = False,
    random_interval: bool = False,
    upper_interval: int = 0,
    lines: int = 0,
    counter: int = 0,
) -> dict:
    return {
        "id": timer_id,
        "name": name,
        "enabled": enabled,
        "repeat": repeat,
        "interval": interval,
        "randomInterval": random_interval,
        "upperInterval": upper_interval,
        "lines": lines,
        "counter": counter,
    }


def make_queue(queue_id: str, name: str, blocking: bool = True) -> dict:
    return {
        "id": queue_id,
        "name": name,
        "blocking": blocking,
    }


def build_export_objects(main_cs_bytes: bytes, version: str):
    bytecode_b64 = base64.b64encode(main_cs_bytes).decode("ascii")

    commands = [
        make_command('f0c00001-7b4a-4e82-9a10-000000000010', '!pcUpdate', group='[sbot_plugin_center] Plugin Center', mode=1, permitted_groups=['Broadcaster']),
        make_command('f0c00001-7b4a-4e82-9a10-000000000011', '!pcGetUpdate', group='[sbot_plugin_center] Plugin Center', mode=1, permitted_groups=['Broadcaster']),
    ]

    timers = [

    ]

    queues = [

    ]

    actions = [
        make_action(
            action_id='f0c00001-7b4a-4e82-9a10-000000000001',
            name='[Plugin Center] - Core - Main Engine',
            group='[sbot_plugin_center] Plugin Center - Core',
            sub_actions=[
                make_core_csharp(name='Plugin Center Core Engine', bytecode_b64=bytecode_b64, guid='f0c00001-7b4a-4e82-9a10-000000000002'),
            ],
        ),
        make_action(
            action_id='f0c00001-7b4a-4e82-9a10-000000000003',
            name='[Plugin Center] - Settings GUI - Open GUI',
            group='[sbot_plugin_center] Plugin Center - Settings GUI',
            triggers=[
                make_test_trigger('f0c00001-7b4a-4e82-9a10-000000000101', variables={}),
            ],
            sub_actions=[
                make_exec_method('OpenSettingsGui', 'f0c00001-7b4a-4e82-9a10-000000000201', 0),
            ],
        ),
        make_action(
            action_id='f0c00001-7b4a-4e82-9a10-000000000004',
            name='[Plugin Center] - Core - Startup Update Check',
            group='[sbot_plugin_center] Plugin Center - Core',
            triggers=[
                make_test_trigger('f0c00001-7b4a-4e82-9a10-000000000102', variables={}),
            ],
            sub_actions=[
                make_comment('ℹ️ TRIGGER OPTIONAL EMPFOHLEN: Core -> Startup (oder Twitch -> Stream Online) hinzufügen, damit beim Start automatisch nach Updates gesucht wird.', '#38BDF8', 'f0c00001-7b4a-4e82-9a10-000000000202', 0),
                make_exec_method('StartupUpdateCheck', 'f0c00001-7b4a-4e82-9a10-000000000203', 1),
            ],
        ),
        make_action(
            action_id='f0c00001-7b4a-4e82-9a10-000000000005',
            name='[Plugin Center] - Core - Update Check (!pcUpdate)',
            group='[sbot_plugin_center] Plugin Center - Core',
            triggers=[
                make_command_trigger('f0c00001-7b4a-4e82-9a10-000000000010', 'f0c00001-7b4a-4e82-9a10-000000000103'),
            ],
            sub_actions=[
                make_exec_method('CheckForUpdate', 'f0c00001-7b4a-4e82-9a10-000000000204', 0),
            ],
        ),
        make_action(
            action_id='f0c00001-7b4a-4e82-9a10-000000000006',
            name='[Plugin Center] - Core - Update Download (!pcGetUpdate)',
            group='[sbot_plugin_center] Plugin Center - Core',
            triggers=[
                make_command_trigger('f0c00001-7b4a-4e82-9a10-000000000011', 'f0c00001-7b4a-4e82-9a10-000000000104'),
            ],
            sub_actions=[
                make_exec_method('DownloadUpdate', 'f0c00001-7b4a-4e82-9a10-000000000205', 0),
            ],
        ),
    ]

    full_import = {
        "meta": {
            'name': 'Streamer.bot Plugin Center',
            'author': 'NEoShadow02',
            "version": version,
            'description': 'Zentraler Plugin-Manager & Installer für alle öffentlichen sbot_*-Plugins',
            'autoRunAction': None,
            'minimumVersion': None,
        },
        "data": {
            "actions": actions,
            "queues": queues,
            "commands": commands,
            "websocketServers": [],
            "websocketClients": [],
            "timers": timers,
        },
        "version": 24,
        "exportedFrom": '1.0.7',
        "minimumVersion": '1.0.0-alpha.1',
    }

    safe_update = {
        "meta": {
            'name': 'Streamer.bot Plugin Center (Core Update)',
            'author': 'NEoShadow02',
            "version": version,
            'description': 'Safe Core-Update für sbot_plugin_center',
            'autoRunAction': None,
            'minimumVersion': None,
        },
        "data": {
            "actions": [actions[0]],
            "queues": [],
            "commands": [],
            "websocketServers": [],
            "websocketClients": [],
            "timers": [],
        },
        "version": 24,
        "exportedFrom": '1.0.7',
        "minimumVersion": '1.0.0-alpha.1',
    }

    return full_import, safe_update


def encode_sb(obj: dict) -> str:
    json_bytes = json.dumps(obj, separators=(",", ":"), ensure_ascii=False).encode("utf-8")
    payload = b"SBAE" + gzip.compress(json_bytes, compresslevel=9, mtime=0)
    sb_string = base64.b64encode(payload).decode("ascii")
    if not sb_string.startswith("U0JBRR+LCAAAAAAA"):
        raise AssertionError("Encoded .sb string does not start with deterministic SBAE GZip header!")
    return sb_string


def decode_sb(sb_string: str) -> dict:
    raw = base64.b64decode(sb_string.strip())
    if raw[:4] != b"SBAE":
        raise ValueError("Missing SBAE magic header")
    return json.loads(gzip.decompress(raw[4:]).decode("utf-8"))


def scan_forbidden_secrets(text: str, label: str) -> None:
    for pat in FORBIDDEN_SECRET_PATTERNS:
        if re.search(pat, text):
            raise AssertionError(f"Forbidden pattern '{pat}' found in {label}!")


def verify_main_cs_xaml(main_cs_text: str) -> None:
    assert not re.search(r"^\s*using\s+System\.Windows\.Shapes\s*;", main_cs_text, re.MULTILINE), (
        "main.cs must NOT contain 'using System.Windows.Shapes;' (CS0104 Path collision)"
    )
    m_xaml = re.search(r'@"(<Window\b[\s\S]*?</Window>)"', main_cs_text)
    if m_xaml is None:
        return
    xaml_text = m_xaml.group(1).replace('""', '"')
    root = ET.fromstring(xaml_text)

    x_ns = "{http://schemas.microsoft.com/winfx/2006/xaml}"
    defined_keys = {e.attrib[f"{x_ns}Key"] for e in root.iter() if f"{x_ns}Key" in e.attrib}
    defined_names = {e.attrib[f"{x_ns}Name"] for e in root.iter() if f"{x_ns}Name" in e.attrib}
    refs = {
        r
        for e in root.iter()
        for v in e.attrib.values()
        for r in re.findall(r"\{StaticResource\s+([A-Za-z0-9_]+)\}", v)
    }
    missing_keys = sorted(refs - defined_keys)
    assert not missing_keys, f"Undefined StaticResource(s) in XAML: {missing_keys}"

    find_names = set(re.findall(r'\.FindName\(\s*"([^"]+)"\s*\)', main_cs_text))
    missing_names = sorted(find_names - defined_names)
    assert not missing_names, f"FindName() calls missing in XAML: {missing_names}"


def find_csharp_subactions(subs: list) -> list:
    found = []
    for s in subs:
        if s.get("type") == 99999:
            found.append(s)
        if s.get("subActions"):
            found.extend(find_csharp_subactions(s["subActions"]))
    return found


def verify_package(sb_path: pathlib.Path, expected_main_bytes: bytes, expected_version: str, is_update: bool) -> str:
    sb_text = sb_path.read_text(encoding="ascii").strip()
    assert sb_text.startswith("U0JBRR+LCAAAAAAA"), f"{sb_path}: invalid SBAE+GZip header"
    obj = decode_sb(sb_text)

    assert obj.get("version") == 24, f"{sb_path}: root version must be 24"
    assert obj.get("exportedFrom") == "1.0.7", f"{sb_path}: exportedFrom must be 1.0.7"
    assert obj.get("minimumVersion") == "1.0.0-alpha.1", f"{sb_path}: minimumVersion missing"
    assert obj["meta"]["version"] == expected_version, f"{sb_path}: meta.version mismatch"

    actions = obj["data"]["actions"]
    commands = obj["data"]["commands"]
    timers = obj["data"]["timers"]

    if is_update:
        assert len(actions) == 1, "update.sb must contain ONLY the Core Engine action"
        assert len(commands) == 0 and len(timers) == 0, "update.sb must not contain commands or timers"

    for a in actions:
        assert isinstance(a.get("collapsedGroups"), list), f"{sb_path}: action '{a.get('name')}' missing collapsedGroups[]"

    core = [a for a in actions if a["id"] == CORE_ACTION_ID]
    assert len(core) == 1, f"{sb_path}: missing core action GUID {CORE_ACTION_ID}"
    cs_subs = find_csharp_subactions(core[0]["subActions"])
    assert len(cs_subs) == 1 and cs_subs[0]["id"] == CORE_CSHARP_SUBACTION_ID, f"{sb_path}: core C# subaction GUID mismatch"
    assert cs_subs[0].get("references") == PORTABLE_REFERENCES, f"{sb_path}: references mismatch"

    embedded_bytes = base64.b64decode(cs_subs[0]["byteCode"])
    assert embedded_bytes == expected_main_bytes, f"{sb_path}: byteCode does not match main.cs byte-for-byte!"

    obj_meta_only = json.loads(json.dumps(obj, ensure_ascii=False))
    for a in obj_meta_only["data"]["actions"]:
        for s in find_csharp_subactions(a.get("subActions", [])):
            s["byteCode"] = ""
    scan_forbidden_secrets(json.dumps(obj_meta_only, ensure_ascii=False), sb_path.name)

    if not is_update:
        action_ids = {a["id"] for a in actions}
        cmd_ids = {c["id"] for c in commands}
        timer_ids = {t["id"] for t in timers}

        def walk_subs(subs):
            for s in subs:
                if s.get("type") == 4:
                    assert s["actionId"] in action_ids, f"Broken RunAction target: {s['actionId']}"
                if s.get("type") == 99998:
                    assert s["executeCodeId"] == CORE_CSHARP_SUBACTION_ID, "Broken ExecuteCSharpMethod executeCodeId"
                if s.get("subActions"):
                    walk_subs(s["subActions"])

        for a in actions:
            walk_subs(a.get("subActions", []))
            for t in a.get("triggers", []):
                if t.get("type") == 401:
                    assert t["commandId"] in cmd_ids, f"Broken command trigger: {t['commandId']}"
                if t.get("type") == 701:
                    assert t["timerId"] in timer_ids, f"Broken timer trigger: {t['timerId']}"

    return sb_text


def verify_sha256sums() -> None:
    assert SHA256SUMS_PATH.exists(), "SHA256SUMS missing!"
    sums = {}
    for line in SHA256SUMS_PATH.read_text(encoding="utf-8").splitlines():
        line = line.strip()
        if not line:
            continue
        m = re.match(r"^([0-9a-f]{64})  (\S+)$", line)
        assert m is not None, f"Invalid SHA256SUMS line: {line}"
        sums[m.group(2)] = m.group(1)
    for path in (IMPORT_SB_PATH, UPDATE_SB_PATH):
        actual = hashlib.sha256(path.read_bytes()).hexdigest().lower()
        assert sums.get(path.name) == actual, f"SHA256 mismatch for {path.name}: {actual} != {sums.get(path.name)}"


def sync_catalog(version: str) -> None:
    if not CATALOG_JSON_PATH.exists() or not version:
        return
    data = json.loads(CATALOG_JSON_PATH.read_text(encoding="utf-8"))
    if data.get("version") != version:
        data["version"] = version
        CATALOG_JSON_PATH.write_text(
            json.dumps(data, indent=2, ensure_ascii=False) + "\n",
            encoding="utf-8",
            newline="\n",
        )
        print(f"[OK] Synced plugin.catalog.json version -> {version}")


def sync_readme_import_block(import_sb: str, version: str) -> None:
    if not README_PATH.exists():
        return
    readme = README_PATH.read_text(encoding="utf-8")
    marker_pat = re.compile(
        r"(<!--\s*IMPORT_SB_START\s*-->[\s\S]*?```[^\n]*\n)(.*?)(\n```[\s\S]*?<!--\s*IMPORT_SB_END\s*-->)",
        re.DOTALL,
    )
    if marker_pat.search(readme):
        updated = marker_pat.sub(lambda m: m.group(1) + import_sb + m.group(3), readme, count=1)
    else:
        details_pat = re.compile(r"(<details>.*?```text\s*\n)(U0JBRR[^\s`]+)(\s*\n```.*?</details>)", re.DOTALL)
        m = details_pat.search(readme)
        if not m:
            print("[WARN] README.md has no IMPORT_SB_START/END markers or <details> import block")
            return
        updated = readme[:m.start(2)] + import_sb + readme[m.end(2):]
    if updated != readme:
        README_PATH.write_text(updated, encoding="utf-8", newline="\n")
        print(f"[OK] Synced README.md inline import string (v{version}).")


def verify_readme_and_catalog(import_sb: str, version: str) -> None:
    if CATALOG_JSON_PATH.exists():
        data = json.loads(CATALOG_JSON_PATH.read_text(encoding="utf-8"))
        assert data.get("version") == version, (
            f"plugin.catalog.json version ({data.get('version')}) != ScriptVersion ({version})"
        )
    if README_PATH.exists():
        readme = README_PATH.read_text(encoding="utf-8")
        if "IMPORT_SB_START" in readme or "U0JBRR" in readme:
            assert import_sb in readme, "README.md inline import string is out of sync with import.sb!"


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument(
        "--verify",
        action="store_true",
        help="Verify import.sb, update.sb, SHA256SUMS, main.cs, XAML, plugin.catalog.json, and README.md",
    )
    args = parser.parse_args()

    main_cs_bytes = MAIN_CS_PATH.read_bytes()
    main_cs_text = main_cs_bytes.decode("utf-8")
    version = extract_script_version(main_cs_text)
    verify_main_cs_xaml(main_cs_text)

    if args.verify:
        import_sb = verify_package(IMPORT_SB_PATH, main_cs_bytes, version, is_update=False)
        verify_package(UPDATE_SB_PATH, main_cs_bytes, version, is_update=True)
        verify_sha256sums()
        verify_readme_and_catalog(import_sb, version)
        print(f"[OK] Verified import.sb, update.sb, SHA256SUMS, catalog, README, and main.cs (v{version}).")
        return 0

    full_obj, update_obj = build_export_objects(main_cs_bytes, version)
    import_sb = encode_sb(full_obj)
    update_sb = encode_sb(update_obj)

    IMPORT_SB_PATH.write_text(import_sb + "\n", encoding="ascii", newline="\n")
    UPDATE_SB_PATH.write_text(update_sb + "\n", encoding="ascii", newline="\n")

    import_sha = hashlib.sha256(IMPORT_SB_PATH.read_bytes()).hexdigest().lower()
    update_sha = hashlib.sha256(UPDATE_SB_PATH.read_bytes()).hexdigest().lower()
    SHA256SUMS_PATH.write_text(
        f"{import_sha}  import.sb\n{update_sha}  update.sb\n",
        encoding="ascii",
        newline="\n",
    )

    sync_catalog(version)
    sync_readme_import_block(import_sb, version)

    verify_package(IMPORT_SB_PATH, main_cs_bytes, version, is_update=False)
    verify_package(UPDATE_SB_PATH, main_cs_bytes, version, is_update=True)
    verify_sha256sums()
    verify_readme_and_catalog(import_sb, version)

    print(f"[OK] Generated & verified import.sb ({len(import_sb)} chars), update.sb ({len(update_sb)} chars), SHA256SUMS (v{version}).")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
