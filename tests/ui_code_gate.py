#!/usr/bin/env python3
from __future__ import annotations

import argparse
import ast
import io
import json
import os
import re
import sys
import tokenize
from dataclasses import dataclass
from pathlib import Path

SKIP_DIRS = {
    ".git",
    ".vs",
    ".claude",
    ".venv",
    "venv",
    "__pycache__",
    "node_modules",
    "bin",
    "obj",
    "packages",
    "dist",
    "release",
    "inputs",
}

COMMENT_EXTENSIONS = {
    ".cs",
    ".ts",
    ".tsx",
    ".js",
    ".jsx",
    ".mjs",
    ".cjs",
    ".py",
    ".ps1",
}

DIRECTIVE_PREFIXES = (
    "eslint-disable",
    "eslint-enable",
    "@ts-expect-error",
    "@ts-ignore",
    "@ts-nocheck",
    "prettier-ignore",
    "biome-ignore",
    "c8 ignore",
    "istanbul ignore",
    "noqa",
    "type: ignore",
    "pragma:",
    "pyright:",
    "pylint:",
    "ruff:",
    "fmt: off",
    "fmt: on",
    "isort:",
)

BUTTON_KEY_EXACT = {
    "Install",
    "Restore",
    "Browse",
    "Notices",
    "Cancel",
    "Submit",
    "Close",
    "CopyRequest",
    "ExportRequest",
    "PasteReply",
    "ImportFile",
    "ClearReply",
    "WatchBrowse",
    "OptApply",
    "OptRestore",
    "ToolSaveSettings",
    "ToolOpenDir",
    "ToolOpenFile",
    "ToolInspectPaste",
}

BUTTON_KEY_RE = re.compile(r"(?:^Tab[A-Za-z0-9_]*|(?:Btn|Button)$)")

SYMBOL_ONLY_RE = re.compile(r"^[\W_]+$|^文/A$")

BUTTON_FORBIDDEN_FIXED = (
    "并且",
    "同时",
    "然后",
    "收起",
    "折叠",
    "备料袋",
    "（",
    "(",
    "。",
    "！",
    "して",
    "へ追加",
    "に折りたたむ",
)

BUTTON_SAFE_CONJ_RE = re.compile(r"(?:合并|归并|并入|并行|并发|并列|并购)")
BUTTON_SAFE_DEST_RE = re.compile(r"(?:到达|到達|到着|到位|到期|签到|收到|截至|至急|至少|乃至)")
BUTTON_DEST_RE = re.compile(r"[到至].+")

BUTTON_FORBIDDEN_EN_RE = re.compile(r"\b(?:and|into|then|while)\b|[()]", re.IGNORECASE)

BANNED_ENGINEERING_RE = re.compile(
    r"\bfallback\b|\blegacy\b|\bworkaround\b|\bVIN17\b|\bNotBefore\b|\bNotAfter\b|\bSCB\s+JSON\b|\bNCD\s+ZIP\b|\bResult:\s*0\b|兼容层|向下兼容|临时方案|代码签名|免责|互換レイヤー|コード署名|フォールバック|レガシー|ワークアラウンド",
    re.IGNORECASE,
)

BANNED_AI_FILLER_PHRASES = (
    "已自动记录",
    "已自动备份",
    "自动备份原版",
    "自動で元値を",
    "backed up automatically",
    "自动交付",
    "auto-delivery",
    "弹窗时自动",
    "至下方",
    "拖入此处",
    "粘贴文本后点击",
    "勾选后应用",
    "并收起",
    "折叠为",
    "到备料袋",
)

CS_ENTRY_RE = re.compile(
    r't\["([^"]+)"\]\s*=\s*new\s+Entry\(\s*"((?:\\.|[^"])*)"\s*,\s*"((?:\\.|[^"])*)"\s*,\s*"((?:\\.|[^"])*)"\s*\)'
)

CS_CASE_RE = re.compile(
    r'case\s+"([^"]+)"\s*:\s*zh\s*=\s*"((?:\\.|[^"])*)"\s*;\s*en\s*=\s*"((?:\\.|[^"])*)"\s*;\s*ja\s*=\s*"((?:\\.|[^"])*)"\s*;'
)

REGEX_PREV_KEYWORDS = {
    "return",
    "throw",
    "case",
    "delete",
    "void",
    "typeof",
    "instanceof",
    "in",
    "of",
    "new",
    "yield",
    "await",
    "else",
    "do",
    "export",
    "default",
}

REGEX_PAREN_KEYWORDS = {"if", "while", "for", "with"}

REGEX_PREV_CHARS = set("([,{;:?=!&|^~+-*%<>")


@dataclass(frozen=True)
class Violation:
    path: str
    line: int
    kind: str
    detail: str

    def format(self) -> str:
        return f"{self.path}:{self.line}: [{self.kind}] {self.detail}"


def is_allowed_directive(raw_comment: str, is_ps1: bool = False) -> bool:
    lowered = raw_comment.strip().lower()
    if is_ps1 and re.match(r"^requires(?:\s|$)", lowered):
        return True
    for prefix in DIRECTIVE_PREFIXES:
        if lowered.startswith(prefix):
            return True
    return False


def scan_python_comments(path: str, source: str) -> list[Violation]:
    violations: list[Violation] = []
    seen_lines: set[int] = set()
    try:
        tokens = list(tokenize.generate_tokens(io.StringIO(source).readline))
        for tok in tokens:
            if tok.type == tokenize.COMMENT:
                line_no = tok.start[0]
                body = tok.string[1:].strip()
                if line_no <= 2 and (tok.string.startswith("#!") or "coding" in body.lower()):
                    continue
                if is_allowed_directive(body):
                    continue
                if line_no not in seen_lines:
                    seen_lines.add(line_no)
                    violations.append(Violation(path, line_no, "comment", tok.string.strip()[:80]))
    except (tokenize.TokenError, IndentationError) as exc:
        violations.append(Violation(path, 1, "parse-error", str(exc)))
        return violations

    try:
        tree = ast.parse(source)
    except SyntaxError as exc:
        violations.append(Violation(path, exc.lineno or 1, "parse-error", str(exc)))
        return violations

    for node in ast.walk(tree):
        if isinstance(node, (ast.Module, ast.ClassDef, ast.FunctionDef, ast.AsyncFunctionDef)):
            if not node.body:
                continue
            first = node.body[0]
            if isinstance(first, ast.Expr) and isinstance(first.value, ast.Constant) and isinstance(first.value.value, str):
                snippet = first.value.value.strip().splitlines()[0][:60] if first.value.value.strip() else ""
                violations.append(Violation(path, first.lineno, "docstring", repr(snippet)))
    return sorted(violations, key=lambda v: (v.line, v.kind))


def _scan_cs_normal_string(source: str, i: int, quote: str, line: int) -> tuple[int, int]:
    n = len(source)
    i += 1
    while i < n:
        if source[i] == "\n":
            line += 1
            i += 1
            break
        if source[i] == "\\":
            if i + 1 < n and source[i + 1] == "\n":
                line += 1
            i += 2
            continue
        if source[i] == quote:
            i += 1
            break
        i += 1
    return i, line


def _scan_cs_raw_string(source: str, i: int, line: int) -> tuple[int, int]:
    n = len(source)
    q_len = 0
    while i + q_len < n and source[i + q_len] == '"':
        q_len += 1
    i += q_len
    closing = '"' * q_len
    while i < n:
        if source[i] == "\n":
            line += 1
        if source[i : i + q_len] == closing:
            i += q_len
            break
        i += 1
    return i, line


def _scan_cs_string_literal(
    source: str, i: int, line: int, verbatim: bool, interpolated: bool
) -> tuple[int, int]:
    n = len(source)
    brace_depth = 0
    while i < n:
        ch = source[i]
        if brace_depth > 0:
            if ch == "\n":
                line += 1
                i += 1
            elif source.startswith('"""', i):
                i, line = _scan_cs_raw_string(source, i, line)
            elif source.startswith('@"', i) or source.startswith('$@"', i) or source.startswith('@$"', i):
                sub_interp = "$" in source[i : i + 2]
                prefix_len = 3 if sub_interp else 2
                i, line = _scan_cs_string_literal(source, i + prefix_len, line, True, sub_interp)
            elif source.startswith('$"', i):
                i, line = _scan_cs_string_literal(source, i + 2, line, False, True)
            elif ch == '"' or ch == "'":
                i, line = _scan_cs_normal_string(source, i, ch, line)
            elif ch == "{":
                brace_depth += 1
                i += 1
            elif ch == "}":
                brace_depth -= 1
                i += 1
            else:
                i += 1
            continue

        if ch == "\n":
            line += 1
            i += 1
            if not verbatim:
                break
        elif interpolated and ch == "{":
            if i + 1 < n and source[i + 1] == "{":
                i += 2
            else:
                brace_depth = 1
                i += 1
        elif interpolated and ch == "}" and i + 1 < n and source[i + 1] == "}":
            i += 2
        elif not verbatim and ch == "\\":
            if i + 1 < n and source[i + 1] == "\n":
                line += 1
            i += 2
        elif ch == '"':
            if verbatim and i + 1 < n and source[i + 1] == '"':
                i += 2
            else:
                i += 1
                break
        else:
            i += 1
    return i, line


def scan_cs_comments(path: str, source: str) -> list[Violation]:
    violations: list[Violation] = []
    n = len(source)
    i = 0
    line = 1
    while i < n:
        ch = source[i]
        if ch == "\n":
            line += 1
            i += 1
            continue
        if source.startswith('"""', i):
            i, line = _scan_cs_raw_string(source, i, line)
            continue
        if source.startswith('@"', i) or source.startswith('$@"', i) or source.startswith('@$"', i):
            interpolated = "$" in source[i : i + 2]
            prefix_len = 3 if interpolated else 2
            i, line = _scan_cs_string_literal(source, i + prefix_len, line, True, interpolated)
            continue
        if source.startswith('$"', i):
            i, line = _scan_cs_string_literal(source, i + 2, line, False, True)
            continue
        if ch == '"' or ch == "'":
            i, line = _scan_cs_normal_string(source, i, ch, line)
            continue
        if source.startswith("//", i):
            start_line = line
            end = source.find("\n", i)
            if end == -1:
                end = n
            body = source[i + 2 : end].strip()
            if not is_allowed_directive(body):
                violations.append(Violation(path, start_line, "comment", source[i:end].strip()[:80]))
            i = end
            continue
        if source.startswith("/*", i):
            start_line = line
            end = source.find("*/", i + 2)
            if end == -1:
                body = source[i + 2 :].strip()
                violations.append(Violation(path, start_line, "comment", body[:80]))
                break
            block = source[i + 2 : end]
            if not is_allowed_directive(block):
                snippet = block.strip().splitlines()[0][:80] if block.strip() else "/**/"
                violations.append(Violation(path, start_line, "comment", snippet))
            line += block.count("\n")
            i = end + 2
            continue
        i += 1
    return violations


def _scan_js_string(source: str, i: int, quote: str, line: int) -> tuple[int, int]:
    n = len(source)
    i += 1
    while i < n:
        if source[i] == "\n":
            line += 1
            i += 1
            break
        if source[i] == "\\":
            if i + 1 < n and source[i + 1] == "\n":
                line += 1
            i += 2
            continue
        if source[i] == quote:
            i += 1
            break
        i += 1
    return i, line


def _skip_ts_type_args(source: str, i: int) -> int | None:
    n = len(source)
    if i >= n or source[i] != "<" or source.startswith("<<", i) or source.startswith("<=", i):
        return None
    depth = 1
    j = i + 1
    while j < n:
        c = source[j]
        if c == '"' or c == "'":
            j, _ = _scan_js_string(source, j, c, 1)
            continue
        if c == ";":
            return None
        if c == "<":
            depth += 1
        elif c == ">":
            if j > 0 and source[j - 1] == "=":
                j += 1
                continue
            depth -= 1
            if depth == 0:
                return j + 1
        j += 1
    return None


def _looks_like_ts_generic_fn_tail(source: str, idx_after_gt: int) -> bool:
    n = len(source)
    k = idx_after_gt
    while k < n and source[k] in " \t\r\n":
        k += 1
    if k >= n or source[k] != "(":
        return False
    depth = 1
    p = k + 1
    while p < n and depth > 0:
        pc = source[p]
        if pc == '"' or pc == "'":
            p, _ = _scan_js_string(source, p, pc, 1)
            continue
        if pc == "(":
            depth += 1
        elif pc == ")":
            depth -= 1
        p += 1
    if depth != 0:
        return False
    while p < n and source[p] in " \t\r\n":
        p += 1
    return p < n and (source.startswith("=>", p) or source[p] == ":")


def _advance_jsx_tag_head(source: str, i: int, line: int) -> tuple[int, int]:
    n = len(source)
    if source.startswith("<>", i):
        return i + 1, line
    j = i + 2
    while j < n and (source[j].isalnum() or source[j] in "_$.:-"):
        j += 1
    k = j
    while k < n and source[k] in " \t":
        k += 1
    if k < n and source[k] == "<":
        after_type = _skip_ts_type_args(source, k)
        if after_type is not None:
            line += source[j:after_type].count("\n")
            return after_type, line
    return j, line


def _looks_like_jsx_open(source: str, i: int) -> bool:
    n = len(source)
    if i + 1 >= n:
        return False
    if source.startswith("<>", i):
        return True
    if not (source[i + 1].isalpha() or source[i + 1] in "_$"):
        return False
    j = i + 2
    while j < n and (source[j].isalnum() or source[j] in "_$.:-"):
        j += 1
    k_type = j
    while k_type < n and source[k_type] in " \t":
        k_type += 1
    if k_type < n and source[k_type] == "<":
        after_type = _skip_ts_type_args(source, k_type)
        if after_type is None:
            return False
        j = after_type
    brace_depth = 0
    saw_top_comma = False
    while j < n:
        c = source[j]
        if c == '"' or c == "'":
            j, _ = _scan_js_string(source, j, c, 1)
            continue
        if c == "{":
            brace_depth += 1
        elif c == "}":
            if brace_depth > 0:
                brace_depth -= 1
            else:
                return False
        elif brace_depth == 0:
            if c == ";" or c == "<":
                return False
            if c == ",":
                saw_top_comma = True
            if c == ">":
                if j > 0 and source[j - 1] == "=":
                    return False
                if saw_top_comma:
                    return False
                if _looks_like_ts_generic_fn_tail(source, j + 1):
                    return False
                return True
        j += 1
    return False


def _scan_js_template_segment(source: str, i: int, line: int) -> tuple[int, int, bool]:
    n = len(source)
    while i < n:
        if source[i] == "\n":
            line += 1
            i += 1
        elif source[i] == "\\":
            if i + 1 < n and source[i + 1] == "\n":
                line += 1
            i += 2
        elif source.startswith("${", i):
            return i + 2, line, True
        elif source[i] == "`":
            return i + 1, line, False
        else:
            i += 1
    return i, line, False


def scan_js_comments(path: str, source: str, is_jsx: bool = False) -> list[Violation]:
    violations: list[Violation] = []
    n = len(source)
    i = 0
    line = 1
    can_regex = True
    saw_nl = True
    last_word = ""
    mode_stack: list[str] = []
    brace_depth_stack: list[int] = []
    paren_kw_stack: list[str] = []

    while i < n:
        top_mode = mode_stack[-1] if mode_stack else ""
        if top_mode == "jsx_text":
            ch = source[i]
            if ch == "\n":
                line += 1
                i += 1
            elif ch == "{":
                mode_stack.append("jsx_child_expr")
                brace_depth_stack.append(1)
                can_regex = True
                saw_nl = False
                last_word = ""
                i += 1
            elif source.startswith("</", i):
                end = source.find(">", i + 2)
                if end == -1:
                    break
                line += source[i : end + 1].count("\n")
                i = end + 1
                mode_stack.pop()
                if not mode_stack or mode_stack[-1] != "jsx_text":
                    can_regex = False
                saw_nl = False
            elif ch == "<" and _looks_like_jsx_open(source, i):
                mode_stack.append("jsx_tag")
                i, line = _advance_jsx_tag_head(source, i, line)
                saw_nl = False
            else:
                i += 1
            continue

        ch = source[i]
        if ch in " \t\r":
            i += 1
            continue
        if ch == "\n":
            line += 1
            saw_nl = True
            i += 1
            continue
        if ch == '"' or ch == "'":
            i, line = _scan_js_string(source, i, ch, line)
            can_regex = False
            saw_nl = False
            last_word = ""
            continue
        if ch == "`":
            i, line, entered_expr = _scan_js_template_segment(source, i + 1, line)
            if entered_expr:
                mode_stack.append("template")
                brace_depth_stack.append(1)
                can_regex = True
            else:
                can_regex = False
            saw_nl = False
            last_word = ""
            continue
        if source.startswith("//", i):
            start_line = line
            end = source.find("\n", i)
            if end == -1:
                end = n
            body = source[i + 2 : end].strip()
            if not is_allowed_directive(body):
                violations.append(Violation(path, start_line, "comment", source[i:end].strip()[:80]))
            i = end
            continue
        if source.startswith("/*", i):
            start_line = line
            end = source.find("*/", i + 2)
            if end == -1:
                violations.append(Violation(path, start_line, "comment", source[i + 2 :].strip()[:80]))
                break
            block = source[i + 2 : end]
            if not is_allowed_directive(block):
                snippet = block.strip().splitlines()[0][:80] if block.strip() else "/**/"
                violations.append(Violation(path, start_line, "comment", snippet))
            line += block.count("\n")
            i = end + 2
            continue
        if top_mode == "jsx_tag":
            if ch == "{":
                mode_stack.append("jsx_attr_expr")
                brace_depth_stack.append(1)
                can_regex = True
                saw_nl = False
                last_word = ""
                i += 1
                continue
            if source.startswith("/>", i):
                mode_stack.pop()
                i += 2
                if not mode_stack or mode_stack[-1] != "jsx_text":
                    can_regex = False
                saw_nl = False
                last_word = ""
                continue
            if ch == ">":
                mode_stack[-1] = "jsx_text"
                i += 1
                saw_nl = False
                last_word = ""
                continue
            i += 1
            continue
        if ch == "}" and top_mode in {"template", "jsx_attr_expr", "jsx_child_expr"}:
            brace_depth_stack[-1] -= 1
            i += 1
            saw_nl = False
            last_word = ""
            if brace_depth_stack[-1] == 0:
                brace_depth_stack.pop()
                finished_mode = mode_stack.pop()
                if finished_mode == "template":
                    i, line, entered_expr = _scan_js_template_segment(source, i, line)
                    if entered_expr:
                        mode_stack.append("template")
                        brace_depth_stack.append(1)
                        can_regex = True
                    else:
                        can_regex = False
                else:
                    can_regex = False
            else:
                can_regex = False
            continue
        if ch == "{" and top_mode in {"template", "jsx_attr_expr", "jsx_child_expr"}:
            brace_depth_stack[-1] += 1
            can_regex = True
            saw_nl = False
            last_word = ""
            i += 1
            continue
        if is_jsx and can_regex and ch == "<" and _looks_like_jsx_open(source, i):
            mode_stack.append("jsx_tag")
            i, line = _advance_jsx_tag_head(source, i, line)
            saw_nl = False
            last_word = ""
            continue
        if ch == "/" and can_regex:
            j = i + 1
            in_class = False
            closed = False
            while j < n and source[j] != "\n":
                rc = source[j]
                if rc == "\\":
                    j += 2
                    continue
                if rc == "[":
                    in_class = True
                elif rc == "]" and in_class:
                    in_class = False
                elif rc == "/" and not in_class:
                    j += 1
                    while j < n and source[j].isalpha():
                        j += 1
                    closed = True
                    break
                j += 1
            if closed:
                i = j
                can_regex = False
                saw_nl = False
                last_word = ""
                continue
        if ch.isalpha() or ch == "_" or ch == "$":
            j = i + 1
            while j < n and (source[j].isalnum() or source[j] in "_$"):
                j += 1
            word = source[i:j]
            can_regex = word in REGEX_PREV_KEYWORDS
            saw_nl = False
            last_word = word
            i = j
            continue
        if ch.isdigit():
            j = i + 1
            while j < n and (source[j].isalnum() or source[j] in "._"):
                j += 1
            can_regex = False
            saw_nl = False
            last_word = ""
            i = j
            continue
        if source.startswith("++", i) or source.startswith("--", i):
            can_regex = False
            saw_nl = False
            last_word = ""
            i += 2
            continue
        if source.startswith("!=", i):
            can_regex = True
            saw_nl = False
            last_word = ""
            i += 3 if source.startswith("!==", i) else 2
            continue
        if ch == "!":
            can_regex = can_regex or saw_nl
            saw_nl = False
            last_word = ""
            i += 1
            continue
        if source.startswith("=>", i):
            can_regex = True
            saw_nl = False
            last_word = ""
            i += 2
            continue
        if ch == "(":
            paren_kw_stack.append(last_word)
            can_regex = True
            saw_nl = False
            last_word = ""
            i += 1
            continue
        if ch == ")":
            kw = paren_kw_stack.pop() if paren_kw_stack else ""
            can_regex = kw in REGEX_PAREN_KEYWORDS
            saw_nl = False
            last_word = ""
            i += 1
            continue
        can_regex = ch in REGEX_PREV_CHARS or ch == "}"
        saw_nl = False
        last_word = ""
        i += 1
    return violations


def scan_ps1_comments(path: str, source: str) -> list[Violation]:
    violations: list[Violation] = []
    n = len(source)
    i = 0
    line = 1
    while i < n:
        ch = source[i]
        if ch == "\n":
            line += 1
            i += 1
            continue
        if (source.startswith("@'", i) or source.startswith('@"', i)) and (i == 0 or source[i - 1] in " \t=(\n"):
            kind_quote = source[i + 1]
            nl = source.find("\n", i + 2)
            if nl != -1 and source[i + 2 : nl].strip() == "":
                i = nl + 1
                line += 1
                while i < n:
                    if source.startswith(kind_quote + "@", i) and (i == 0 or source[i - 1] == "\n"):
                        i += 2
                        break
                    if source[i] == "\n":
                        line += 1
                    i += 1
                continue
        if ch == "'":
            i += 1
            while i < n:
                if source[i] == "\n":
                    line += 1
                    i += 1
                elif source[i] == "'":
                    if i + 1 < n and source[i + 1] == "'":
                        i += 2
                    else:
                        i += 1
                        break
                else:
                    i += 1
            continue
        if ch == '"':
            i += 1
            while i < n:
                if source[i] == "\n":
                    line += 1
                    i += 1
                elif source[i] == "`":
                    if i + 1 < n and source[i + 1] == "\n":
                        line += 1
                    i += 2
                elif source[i] == '"':
                    if i + 1 < n and source[i + 1] == '"':
                        i += 2
                    else:
                        i += 1
                        break
                else:
                    i += 1
            continue
        if source.startswith("<#", i):
            start_line = line
            end = source.find("#>", i + 2)
            if end == -1:
                violations.append(Violation(path, start_line, "comment", source[i + 2 :].strip()[:80]))
                break
            block = source[i + 2 : end]
            snippet = block.strip().splitlines()[0][:80] if block.strip() else "<##>"
            violations.append(Violation(path, start_line, "comment", snippet))
            line += block.count("\n")
            i = end + 2
            continue
        if ch == "#":
            start_line = line
            end = source.find("\n", i)
            if end == -1:
                end = n
            body = source[i + 1 : end].strip()
            if not (
                (start_line <= 2 and body.startswith("!"))
                or is_allowed_directive(body, is_ps1=True)
            ):
                violations.append(Violation(path, start_line, "comment", source[i:end].strip()[:80]))
            i = end
            continue
        i += 1
    return violations


def scan_comments_in_file(file_path: Path) -> list[Violation]:
    ext = file_path.suffix.lower()
    if ext not in COMMENT_EXTENSIONS:
        return []
    text = file_path.read_text(encoding="utf-8-sig", errors="replace")
    norm_path = str(file_path).replace("\\", "/")
    if ext == ".py":
        return scan_python_comments(norm_path, text)
    if ext == ".cs":
        return scan_cs_comments(norm_path, text)
    if ext in {".js", ".jsx", ".mjs", ".cjs", ".ts", ".tsx"}:
        return scan_js_comments(norm_path, text, is_jsx=ext in {".jsx", ".tsx"})
    if ext == ".ps1":
        return scan_ps1_comments(norm_path, text)
    return []


def is_button_key(key: str) -> bool:
    return key in BUTTON_KEY_EXACT or BUTTON_KEY_RE.search(key) is not None


def count_cjk_units(text: str) -> int:
    cleaned = text.strip()
    if not cleaned:
        return 0
    cjk_count = 0
    ascii_words = 0
    in_ascii = False
    for ch in cleaned:
        if ch.isspace() or ch in "/·・—-":
            in_ascii = False
            continue
        code = ord(ch)
        is_cjk = (
            0x4E00 <= code <= 0x9FFF
            or 0x3040 <= code <= 0x30FF
            or 0xFF65 <= code <= 0xFF9F
        )
        if is_cjk:
            cjk_count += 1
            in_ascii = False
        elif ch.isalnum():
            if not in_ascii:
                ascii_words += 1
                in_ascii = True
        else:
            in_ascii = False
    return cjk_count + ascii_words


def infer_flat_json_lang(file_name: str, text: str) -> str:
    has_kana = False
    has_cjk = False
    for ch in text:
        code = ord(ch)
        if 0x3040 <= code <= 0x30FF or 0xFF65 <= code <= 0xFF9F:
            has_kana = True
        elif 0x4E00 <= code <= 0x9FFF:
            has_cjk = True
    if has_kana:
        return "ja"
    lowered = file_name.lower()
    if has_cjk:
        if re.search(r"(?:^|[._-])ja(?:[._-]jp)?\.json$", lowered):
            return "ja"
        return "zh"
    return "en"


def _find_zh_ja_button_syntax_issue(text: str) -> str | None:
    for bad in BUTTON_FORBIDDEN_FIXED:
        if bad in text:
            return bad
    if "并" in BUTTON_SAFE_CONJ_RE.sub("", text):
        return "并"
    cleaned_dest = BUTTON_SAFE_DEST_RE.sub("", text)
    m_dest = BUTTON_DEST_RE.search(cleaned_dest)
    if m_dest:
        return m_dest.group(0)[0]
    return None


def check_ui_record(path: str, line: int, key: str, zh: str | None, en: str | None, ja: str | None) -> list[Violation]:
    violations: list[Violation] = []
    entries = [("zh", zh), ("en", en), ("ja", ja)]
    for lang, val in entries:
        if not val:
            continue
        m = BANNED_ENGINEERING_RE.search(val)
        if m:
            violations.append(Violation(path, line, "ui-jargon", f"{key}.{lang} contains {m.group(0)!r}: {val!r}"))
        lowered = val.lower()
        for phrase in BANNED_AI_FILLER_PHRASES:
            if phrase.lower() in lowered:
                violations.append(Violation(path, line, "ui-ai-filler", f"{key}.{lang} contains {phrase!r}: {val!r}"))
                break

    if is_button_key(key):
        for lang, val in entries:
            if not val:
                continue
            stripped = val.strip()
            if SYMBOL_ONLY_RE.match(stripped):
                continue
            if lang in {"zh", "ja"}:
                bad = _find_zh_ja_button_syntax_issue(stripped)
                if bad is not None:
                    violations.append(Violation(path, line, "ui-button-syntax", f"{key}.{lang} has {bad!r}: {val!r}"))
                units = count_cjk_units(stripped)
                limit = 6 if lang == "zh" else 8
                if units > limit:
                    violations.append(Violation(path, line, "ui-button-length", f"{key}.{lang} length {units} > {limit}: {val!r}"))
            elif lang == "en":
                if BUTTON_FORBIDDEN_EN_RE.search(stripped):
                    violations.append(Violation(path, line, "ui-button-syntax", f"{key}.en has forbidden word/paren: {val!r}"))
                words = [w for w in re.split(r"[\s/]+", stripped) if w]
                if len(words) > 3:
                    violations.append(Violation(path, line, "ui-button-length", f"{key}.en words {len(words)} > 3: {val!r}"))
    return violations


def _scan_json_node(norm_path: str, file_name: str, key: str, node: object, lang_hint: str | None) -> list[Violation]:
    if isinstance(node, str):
        lang = lang_hint if lang_hint in {"zh", "en", "ja"} else infer_flat_json_lang(file_name, node)
        return check_ui_record(
            norm_path,
            1,
            key,
            node if lang == "zh" else None,
            node if lang == "en" else None,
            node if lang == "ja" else None,
        )
    if isinstance(node, dict):
        if any(isinstance(node.get(k), str) for k in ("zh", "en", "ja")):
            return check_ui_record(
                norm_path,
                1,
                key,
                node.get("zh") if isinstance(node.get("zh"), str) else None,
                node.get("en") if isinstance(node.get("en"), str) else None,
                node.get("ja") if isinstance(node.get("ja"), str) else None,
            )
        violations: list[Violation] = []
        for sub_key, sub_val in node.items():
            sub_str = str(sub_key)
            next_hint = sub_str if sub_str in {"zh", "en", "ja"} and isinstance(sub_val, dict) else lang_hint
            violations.extend(_scan_json_node(norm_path, file_name, sub_str, sub_val, next_hint))
        return violations
    if isinstance(node, list):
        violations: list[Violation] = []
        for idx, item in enumerate(node):
            violations.extend(_scan_json_node(norm_path, file_name, f"{key}[{idx}]", item, lang_hint))
        return violations
    return []


CS_MSGBOX_CALL_RE = re.compile(r"MessageBox\.Show\s*\(([^;]{1,400})\)")
CS_STRING_LIT_RE = re.compile(r'"((?:\\.|[^"])+)"')


def _scan_cs_messagebox_literals(path: str, source: str) -> list[Violation]:
    violations: list[Violation] = []
    for call_m in CS_MSGBOX_CALL_RE.finditer(source):
        args_text = call_m.group(1)
        for lit_m in CS_STRING_LIT_RE.finditer(args_text):
            prefix = args_text[:lit_m.start()].rstrip()
            if prefix.endswith(".Get(") or prefix.endswith("Get("):
                continue
            lit = lit_m.group(1)
            if not lit.strip():
                continue
            line = source.count("\n", 0, call_m.start() + lit_m.start()) + 1
            violations.append(Violation(path, line, "ui-hardcoded-dialog", f"MessageBox literal {lit!r}"))
    return violations


def scan_ui_file(file_path: Path) -> list[Violation]:
    norm_path = str(file_path).replace("\\", "/")
    ext = file_path.suffix.lower()
    text = file_path.read_text(encoding="utf-8-sig", errors="replace")
    violations: list[Violation] = []
    if ext == ".json":
        try:
            data = json.loads(text)
        except ValueError as exc:
            return [Violation(norm_path, 1, "parse-error", str(exc))]
        if isinstance(data, dict):
            for key, val in data.items():
                key_str = str(key)
                hint = key_str if key_str in {"zh", "en", "ja"} and isinstance(val, dict) else None
                violations.extend(_scan_json_node(norm_path, file_path.name, key_str, val, hint))
        return violations

    if ext == ".cs":
        for pat in (CS_ENTRY_RE, CS_CASE_RE):
            for m in pat.finditer(text):
                line = text.count("\n", 0, m.start()) + 1
                key, zh, en, ja = m.group(1), m.group(2), m.group(3), m.group(4)
                violations.extend(check_ui_record(norm_path, line, key, zh, en, ja))
        violations.extend(_scan_cs_messagebox_literals(norm_path, text))
        return violations

    return []


def iter_target_files(paths: list[str], extensions: set[str]) -> list[Path]:
    found: list[Path] = []
    for raw in paths:
        p = Path(raw)
        if p.is_file():
            if p.suffix.lower() in extensions:
                found.append(p)
            continue
        if p.is_dir():
            for root, dirs, files in os.walk(p):
                dirs[:] = sorted(d for d in dirs if d not in SKIP_DIRS)
                for name in sorted(files):
                    fp = Path(root) / name
                    if fp.suffix.lower() in extensions:
                        found.append(fp)
    return found


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--check-comments", nargs="*", default=[])
    ap.add_argument("--check-cs-ui", nargs="*", default=[])
    ap.add_argument("paths", nargs="*")
    args = ap.parse_args(argv)

    comment_targets = list(args.check_comments)
    ui_targets = list(args.check_cs_ui)
    if args.paths:
        comment_targets.extend(args.paths)
        ui_targets.extend(args.paths)

    if not comment_targets and not ui_targets:
        ap.error("provide --check-comments, --check-cs-ui, or positional paths")

    violations: list[Violation] = []
    if comment_targets:
        for fp in iter_target_files(comment_targets, COMMENT_EXTENSIONS):
            violations.extend(scan_comments_in_file(fp))
    if ui_targets:
        for fp in iter_target_files(ui_targets, {".cs", ".json"}):
            violations.extend(scan_ui_file(fp))

    for v in violations:
        print(v.format())
    return 1 if violations else 0


if __name__ == "__main__":
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
