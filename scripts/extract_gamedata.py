#!/usr/bin/env python3
"""
Extracts P_CENTERS, P_BLINDS, P_TAGS, P_SEALS, P_STAKES, P_CARDS, and zh_CN/en-us
localization directly from Balatro.exe (1.0.1o-FULL) into data/gamedata.json.
"""
import argparse
import json
import os
import re
import string
import zipfile
from pathlib import Path

DEFAULT_OUTPUT = Path(__file__).resolve().parents[1] / "data" / "gamedata.json"


def local_path(value):
    # Accept a copied Windows drive path when invoked from WSL.
    if os.name != "nt" and re.match(r"^[A-Za-z]:[\\/]", value):
        return Path("/mnt") / value[0].lower() / value[3:].replace("\\", "/")
    return Path(value).expanduser()


def find_balatro_exe():
    for drive in string.ascii_lowercase[2:]:
        root = Path(f"{drive}:/") if os.name == "nt" else Path("/mnt") / drive
        for library in ("Program Files (x86)/Steam", "steam", "SteamLibrary"):
            exe = root / library / "steamapps/common/Balatro/Balatro.exe"
            if exe.is_file():
                return exe
    return None


class LuaParser:
    def __init__(self, text: str):
        # Strip Lua single-line comments (--...) outside strings safely during lexing
        self.tokens = self._tokenize(text)
        self.pos = 0

    @staticmethod
    def _tokenize(text: str):
        tokens = []
        i = 0
        n = len(text)
        while i < n:
            c = text[i]
            if c in " \t\r\n":
                i += 1
                continue
            # Comments
            if c == "-" and i + 1 < n and text[i + 1] == "-":
                if i + 3 < n and text[i + 2 : i + 4] == "[[":
                    end = text.find("]]", i + 4)
                    i = n if end == -1 else end + 2
                else:
                    end = text.find("\n", i + 2)
                    i = n if end == -1 else end + 1
                continue
            # Strings
            if c in ("'", '"'):
                quote = c
                i += 1
                buf = []
                while i < n and text[i] != quote:
                    if text[i] == "\\" and i + 1 < n:
                        esc = text[i + 1]
                        if esc == "n":
                            buf.append("\n")
                        elif esc == "r":
                            buf.append("\r")
                        elif esc == "t":
                            buf.append("\t")
                        else:
                            buf.append(esc)
                        i += 2
                    else:
                        buf.append(text[i])
                        i += 1
                i += 1  # closing quote
                tokens.append(("STR", "".join(buf)))
                continue
            # Punctuation
            if c in "{}[]=,();":
                tokens.append(("SYM", c))
                i += 1
                continue
            # Numbers (including negative and scientific)
            m_num = re.match(r"-?(?:\d+\.\d*|\.\d+|\d+)(?:[eE][+-]?\d+)?", text[i:])
            if m_num and (c.isdigit() or (c in "-." and (not tokens or tokens[-1] in [("SYM", "="), ("SYM", "{"), ("SYM", ","), ("SYM", "[")]))):
                s = m_num.group(0)
                val = float(s) if ("." in s or "e" in s or "E" in s) else int(s)
                tokens.append(("NUM", val))
                i += len(s)
                continue
            # Identifiers / keywords
            m_id = re.match(r"[A-Za-z_][A-Za-z0-9_.]*", text[i:])
            if m_id:
                s = m_id.group(0)
                tokens.append(("ID", s))
                i += len(s)
                continue
            # Skip any other operators (e.g. + * / in unused fields)
            tokens.append(("OP", c))
            i += 1
        return tokens

    def peek(self, offset=0):
        idx = self.pos + offset
        return self.tokens[idx] if idx < len(self.tokens) else (None, None)

    def next(self):
        tok = self.peek()
        self.pos += 1
        return tok

    def parse_value(self):
        ttype, tval = self.peek()
        if ttype == "SYM" and tval == "{":
            return self.parse_table()
        if ttype == "STR":
            self.next()
            return tval
        if ttype == "NUM":
            self.next()
            return tval
        if ttype == "ID":
            self.next()
            if tval == "true":
                return True
            if tval == "false":
                return False
            if tval == "nil":
                return None
            # Function call like HEX('a84024')
            if self.peek() == ("SYM", "("):
                self.next()  # (
                arg = None
                if self.peek() != ("SYM", ")"):
                    arg = self.parse_value()
                    while self.peek() != ("SYM", ")") and self.peek()[0] is not None:
                        if self.peek() == ("SYM", ","):
                            self.next()
                            self.parse_value()
                        else:
                            self.next()
                if self.peek() == ("SYM", ")"):
                    self.next()
                if tval == "HEX" and isinstance(arg, str):
                    return "#" + arg
                return str(arg) if arg is not None else tval
            return tval
        self.next()
        return None

    def parse_table(self):
        assert self.next() == ("SYM", "{")
        arr = []
        obj = {}
        is_obj = False
        idx = 1
        while self.peek() != ("SYM", "}") and self.peek()[0] is not None:
            ttype, tval = self.peek()
            if ttype == "SYM" and tval == "[":
                is_obj = True
                self.next()  # [
                k = self.parse_value()
                assert self.next() == ("SYM", "]")
                assert self.next() == ("SYM", "=")
                v = self.parse_value()
                obj[str(k)] = v
            elif ttype == "ID" and self.peek(1) == ("SYM", "="):
                is_obj = True
                k = self.next()[1]
                self.next()  # =
                v = self.parse_value()
                obj[k] = v
            else:
                v = self.parse_value()
                arr.append(v)
                obj[str(idx)] = v
                idx += 1
            if self.peek() in (("SYM", ","), ("SYM", ";")):
                self.next()
        if self.peek() == ("SYM", "}"):
            self.next()
        if not is_obj:
            return arr
        return obj


def extract_named_table(lua_src: str, marker: str):
    start = lua_src.find(marker)
    assert start != -1, f"Marker not found: {marker}"
    brace_start = lua_src.find("{", start)
    depth = 0
    in_str = None
    i = brace_start
    n = len(lua_src)
    while i < n:
        c = lua_src[i]
        if in_str:
            if c == "\\":
                i += 2
                continue
            if c == in_str:
                in_str = None
        else:
            if c in ("'", '"'):
                in_str = c
            elif c == "{":
                depth += 1
            elif c == "}":
                depth -= 1
                if depth == 0:
                    snippet = lua_src[brace_start : i + 1]
                    return LuaParser(snippet).parse_table()
        i += 1
    raise RuntimeError(f"Unclosed table for {marker}")


def clean_loc_text(lines):
    if not isinstance(lines, list):
        return ""
    cleaned = []
    for line in lines:
        if not isinstance(line, str):
            continue
        # Remove {C:...}, {X:...}, {s:...}, {} formatting tags for clean plain text
        s = re.sub(r"\{[^}]*\}", "", line).strip()
        if s:
            cleaned.append(s)
    return " / ".join(cleaned)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--exe", type=local_path, default=os.getenv("BALATRO_EXE") or None,
                        help="Path to Balatro.exe (default: BALATRO_EXE or Steam auto-detection)")
    parser.add_argument("-o", "--output", type=local_path, default=DEFAULT_OUTPUT,
                        help="Output JSON file (default: project data/gamedata.json)")
    args = parser.parse_args()
    exe = args.exe or find_balatro_exe()
    if not exe or not exe.is_file():
        parser.error(f"Cannot find {exe or 'Balatro.exe'}. Pass --exe or set BALATRO_EXE.")
    if args.output.exists() and args.output.samefile(exe):
        parser.error("Output must be a different file from Balatro.exe.")

    with zipfile.ZipFile(exe) as zf:
        version = zf.read("version.jkr").decode("utf-8").strip().splitlines()[0]
        game_lua = zf.read("game.lua").decode("utf-8")
        zh_lua = zf.read("localization/zh_CN.lua").decode("utf-8")
        en_lua = zf.read("localization/en-us.lua").decode("utf-8")

    p_seals = extract_named_table(game_lua, "self.P_SEALS =")
    p_tags = extract_named_table(game_lua, "self.P_TAGS =")
    p_stakes = extract_named_table(game_lua, "self.P_STAKES =")
    p_blinds = extract_named_table(game_lua, "self.P_BLINDS =")
    p_cards = extract_named_table(game_lua, "self.P_CARDS =")
    p_centers = extract_named_table(game_lua, "self.P_CENTERS =")

    loc_zh = extract_named_table(zh_lua, "return")
    loc_en = extract_named_table(en_lua, "return")

    desc_zh = loc_zh.get("descriptions", {})
    desc_en = loc_en.get("descriptions", {})

    def attach_loc(table_dict, default_set=None):
        for k, v in table_dict.items():
            if not isinstance(v, dict):
                continue
            v["key"] = k
            s = v.get("set") or default_set
            # Boosters live under descriptions.Other in Balatro localization
            zh_entry = None
            en_entry = None
            if s and s in desc_zh and k in desc_zh[s]:
                zh_entry = desc_zh[s][k]
                en_entry = desc_en.get(s, {}).get(k)
            elif s == "Booster":
                # Strip trailing _1/_2/_3/_4 for Other lookup (e.g., p_arcana_normal_1 -> p_arcana_normal)
                base_k = re.sub(r"_\d+$", "", k)
                zh_entry = desc_zh.get("Other", {}).get(base_k) or desc_zh.get("Other", {}).get(k)
                en_entry = desc_en.get("Other", {}).get(base_k) or desc_en.get("Other", {}).get(k)
            elif s == "Seal":
                sk = k.lower() + "_seal"
                zh_entry = desc_zh.get("Other", {}).get(sk)
                en_entry = desc_en.get("Other", {}).get(sk)

            v["name_zh"] = (zh_entry and zh_entry.get("name")) or v.get("name") or k
            v["name_en"] = (en_entry and en_entry.get("name")) or v.get("name") or k
            v["desc_zh"] = clean_loc_text(zh_entry.get("text")) if (zh_entry and isinstance(zh_entry.get("text"), list)) else ""
            v["desc_en"] = clean_loc_text(en_entry.get("text")) if (en_entry and isinstance(en_entry.get("text"), list)) else ""

    attach_loc(p_centers)
    attach_loc(p_blinds, "Blind")
    attach_loc(p_tags, "Tag")
    attach_loc(p_stakes, "Stake")
    attach_loc(p_seals, "Seal")

    # Seal sprite positions in Enhancers.png (from card.lua)
    seal_pos = {
        "Gold": {"x": 2, "y": 0},
        "Purple": {"x": 4, "y": 4},
        "Red": {"x": 5, "y": 4},
        "Blue": {"x": 6, "y": 4},
    }
    for k, pos in seal_pos.items():
        if k in p_seals:
            p_seals[k]["pos"] = pos

    args.output.parent.mkdir(parents=True, exist_ok=True)
    out = {
        "version": version,
        "centers": p_centers,
        "blinds": p_blinds,
        "tags": p_tags,
        "stakes": p_stakes,
        "seals": p_seals,
        "cards": p_cards,
        "suits_zh": loc_zh.get("misc", {}).get("suits_plural", {}),
        "ranks_zh": loc_zh.get("misc", {}).get("ranks", {}),
        "labels_zh": loc_zh.get("misc", {}).get("labels", {}),
        "poker_hands_zh": loc_zh.get("misc", {}).get("poker_hands", {}),
    }
    with args.output.open("w", encoding="utf-8", newline="\n") as f:
        json.dump(out, f, ensure_ascii=False, indent=2)

    print(
        f"Extracted Balatro {version}: "
        f"{len(p_centers)} centers, {len(p_blinds)} blinds, {len(p_tags)} tags, "
        f"{len(p_stakes)} stakes, {len(p_cards)} playing cards -> {args.output}"
    )


if __name__ == "__main__":
    main()
