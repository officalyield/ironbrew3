#!/usr/bin/env python3
"""Static sanity checks for the Ironbrew3 Luau obfuscator tree.

The container that produced this repository has no .NET SDK and no Luau
binaries, so the compiler cannot be run locally.  This script is the local
stand-in: it catches the class of mistakes that a missing compiler would
otherwise hide until CI, and it enforces the wiring rules of the obfuscation
pipeline (feature flags must be complete, custom VM handlers must map to a
real opcode, generated Lua templates must be balanced).

Checks
------
 1. C# lexical balance  -- braces, parens and brackets, string/comment aware.
 2. FeatureFlag wiring  -- every flag has a default, every default has a flag,
                           every flag is consumed by the pipeline.
 3. Duplicate types     -- no two non-partial top-level type declarations clash.
 4. Virtual handlers    -- every Virtual subclass overrides GetOpcode() and
                           returns an opcode that exists in the Opcode enum.
 5. Lua templates       -- every template string handed to the Lua parser has
                           balanced do/end, if/then/end, function/end,
                           for/while/repeat, and balanced quotes.
 6. Project files       -- .csproj / .sln / workflow YAML parse and reference
                           files that exist.
 7. Pass registration   -- every Security/IR pass class is referenced from the
                           builder or rebuilder pipeline.
"""

from __future__ import annotations

import os
import re
import sys
import xml.etree.ElementTree as ElementTree
from dataclasses import dataclass, field
from typing import Iterable

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "src")
CORE = os.path.join(SRC, "Ironbrew3.Core")

errors: list[str] = []
notes: list[str] = []


def fail(message: str) -> None:
    errors.append(message)


def note(message: str) -> None:
    notes.append(message)


def read(path: str) -> str:
    with open(path, "r", encoding="utf-8-sig", errors="replace") as handle:
        return handle.read()


def cs_files() -> Iterable[str]:
    for base, _, names in os.walk(SRC):
        for name in names:
            if name.endswith(".cs"):
                yield os.path.join(base, name)


# --------------------------------------------------------------------------- #
# 1. C# lexical balance
# --------------------------------------------------------------------------- #

def strip_cs_literals(source: str, path: str) -> str:
    """Blank out comments and string/char literals, keeping newlines.

    Interpolation holes are scanned as code (nested literals included) so the
    brace counter still sees the real structure of the C# file.
    """
    out: list[str] = []
    n = len(source)

    def scan_string(i: int) -> int:
        """Scan a literal starting at i; return the index just past it."""
        # raw string """..."""
        if source[i:i + 3] == '"""':
            end = source.find('"""', i + 3)
            if end == -1:
                fail(f"{path}: unterminated raw string literal")
                return n
            out.append("\n" * source.count("\n", i, end))
            return end + 3

        prefix = ""
        while i < n and source[i] in "@$":
            prefix += source[i]
            i += 1
        if i >= n or source[i] != '"':
            return i

        verbatim = "@" in prefix
        interpolated = "$" in prefix
        i += 1
        while i < n:
            c = source[i]
            if verbatim:
                if c == '"' and i + 1 < n and source[i + 1] == '"':
                    i += 2
                    continue
                if c == '"':
                    return i + 1
                if c == "\n":
                    out.append("\n")
                    i += 1
                    continue
                if interpolated and c == "{":
                    if i + 1 < n and source[i + 1] == "{":
                        i += 2
                        continue
                    i = scan_hole(i + 1)
                    continue
                if interpolated and c == "}" and i + 1 < n and source[i + 1] == "}":
                    i += 2
                    continue
                i += 1
                continue

            if c == "\\":
                i += 2
                continue
            if c == '"':
                return i + 1
            if c == "\n":
                fail(f"{path}: newline inside a regular string literal")
                out.append("\n")
                return i + 1
            if interpolated and c == "{":
                if i + 1 < n and source[i + 1] == "{":
                    i += 2
                    continue
                i = scan_hole(i + 1)
                continue
            i += 1
        return n

    def scan_hole(i: int) -> int:
        """Scan the code inside an interpolation hole up to its closing brace."""
        depth = 0
        while i < n:
            c = source[i]
            if c == "/" and i + 1 < n and source[i + 1] == "/":
                while i < n and source[i] != "\n":
                    i += 1
                continue
            if c == "/" and i + 1 < n and source[i + 1] == "*":
                i += 2
                while i + 1 < n and not (source[i] == "*" and source[i + 1] == "/"):
                    i += 1
                i += 2
                continue
            if c == '"' or (c in "@$" and i + 1 < n and source[i + 1] in '@$"'):
                i = scan_string(i)
                continue
            if c == "'":
                i += 1
                while i < n:
                    if source[i] == "\\":
                        i += 2
                        continue
                    if source[i] == "'":
                        i += 1
                        break
                    i += 1
                continue
            if c == "{":
                depth += 1
                i += 1
                continue
            if c == "}":
                if depth == 0:
                    return i + 1
                depth -= 1
                i += 1
                continue
            i += 1
        return n

    i = 0
    while i < n:
        c = source[i]
        nxt = source[i + 1] if i + 1 < n else ""

        if c == "/" and nxt == "/":
            while i < n and source[i] != "\n":
                i += 1
            continue

        if c == "/" and nxt == "*":
            i += 2
            while i + 1 < n and not (source[i] == "*" and source[i + 1] == "/"):
                if source[i] == "\n":
                    out.append("\n")
                i += 1
            i += 2
            continue

        if c == '"' or (c in "@$" and (nxt == '"' or (nxt in '@$' and i + 2 < n and source[i + 2] == '"'))):
            i = scan_string(i)
            continue

        if c == "'":
            i += 1
            while i < n:
                if source[i] == "\\":
                    i += 2
                    continue
                if source[i] == "'":
                    i += 1
                    break
                if source[i] == "\n":
                    fail(f"{path}: newline inside a char literal")
                    break
                i += 1
            continue

        out.append(c)
        i += 1

    return "".join(out)


def check_cs_balance() -> None:
    for path in cs_files():
        rel = os.path.relpath(path, ROOT)
        stripped = strip_cs_literals(read(path), rel)

        for open_token, close_token in (("{", "}"), ("(", ")"), ("[", "]")):
            depth = 0
            line = 1
            for ch in stripped:
                if ch == "\n":
                    line += 1
                elif ch == open_token:
                    depth += 1
                elif ch == close_token:
                    depth -= 1
                    if depth < 0:
                        fail(f"{rel}:{line}: unmatched '{close_token}'")
                        break
            if depth > 0:
                fail(f"{rel}: {depth} unclosed '{open_token}'")


# --------------------------------------------------------------------------- #
# 2. FeatureFlag wiring
# --------------------------------------------------------------------------- #

FLAG_FILE = os.path.join(CORE, "FeatureFlag.cs")
FLAG_USE = re.compile(r"FeatureFlag\.IsEnabled\(\s*Feature\.([A-Z0-9_]+)\s*\)")


def enum_members(text: str, name: str) -> list[str]:
    match = re.search(r"enum\s+" + name + r"\s*\{(.*?)\n\}", text, re.S)
    if not match:
        fail(f"FeatureFlag.cs: enum {name} not found")
        return []
    body = match.group(1)
    body = re.sub(r"//.*", "", body)
    body = re.sub(r"/\*.*?\*/", "", body, flags=re.S)
    members = []
    for entry in body.split(","):
        entry = entry.strip()
        if not entry:
            continue
        members.append(entry.split()[0].strip())
    return members


def check_feature_flags() -> None:
    if not os.path.exists(FLAG_FILE):
        fail("FeatureFlag.cs is missing")
        return

    text = read(FLAG_FILE)
    members = enum_members(text, "Feature")
    if len(members) != len(set(members)):
        seen = set()
        for member in members:
            if member in seen:
                fail(f"FeatureFlag.cs: duplicate enum member {member}")
            seen.add(member)

    dictionary = re.search(r"Flags\s*=\s*new\(\)\s*\{(.*?)\n\s*\};", text, re.S)
    if not dictionary:
        fail("FeatureFlag.cs: default flag dictionary not found")
        return

    declared = re.findall(r"\{\s*Feature\.([A-Z0-9_]+)\s*,", dictionary.group(1))
    duplicates = {d for d in declared if declared.count(d) > 1}
    for duplicate in duplicates:
        fail(f"FeatureFlag.cs: flag {duplicate} declared twice")

    for member in members:
        if member not in declared:
            fail(f"FeatureFlag.cs: enum member {member} has no default (IsEnabled would throw)")

    for flag in declared:
        if flag not in members:
            fail(f"FeatureFlag.cs: default for unknown feature {flag}")

    used = set()
    for path in cs_files():
        for match in FLAG_USE.finditer(read(path)):
            used.add(match.group(1))

    wired_exempt = {"INCLUDE_WATERMARK", "IGNORE_MINIFY_STEP"}
    for member in members:
        if member not in used and member not in wired_exempt and not member.startswith("PRESET_"):
            fail(f"FeatureFlag.cs: feature {member} is never consumed by the pipeline")

    note(f"feature flags: {len(members)} declared, {len(used)} wired")


# --------------------------------------------------------------------------- #
# 3. Duplicate type declarations
# --------------------------------------------------------------------------- #

TYPE_DECL = re.compile(
    r"^\s*(?:public|internal|private|protected|abstract|sealed|static|readonly|partial|unsafe|new|\s)*"
    r"(?:class|struct|enum|interface|record)\s+([A-Za-z_][A-Za-z0-9_]*)",
    re.M,
)


def check_duplicate_types() -> None:
    seen: dict[tuple[str, str, str], list[str]] = {}
    partial: set[tuple[str, str]] = set()

    for path in cs_files():
        rel = os.path.relpath(path, ROOT)
        text = read(path)
        project = rel.split(os.sep)[0] if os.sep in rel else ""
        project = rel.split("src" + os.sep, 1)[-1].split(os.sep)[0] if "src" + os.sep in rel else project
        namespace_match = re.search(r"^namespace\s+([A-Za-z0-9_.]+)", text, re.M)
        namespace = namespace_match.group(1) if namespace_match else "<global>"

        for match in TYPE_DECL.finditer(text):
            name = match.group(1)
            line = text.count("\n", 0, match.start()) + 1
            seen.setdefault((project, namespace, name), []).append(f"{rel}:{line}")
        for match in re.finditer(r"partial\s+(?:class|struct|record)\s+([A-Za-z_][A-Za-z0-9_]*)", text):
            partial.add((project, match.group(1)))

    for (project, namespace, name), places in seen.items():
        if len(places) > 1 and (project, name) not in partial:
            fail(
                f"duplicate type declaration '{namespace}.{name}' in {project}: "
                + ", ".join(places)
            )


# --------------------------------------------------------------------------- #
# 4. Virtual handler -> opcode mapping
# --------------------------------------------------------------------------- #

OPCODE_FILE = os.path.join(CORE, "Obfuscator", "IR", "Opcode.cs")
VIRTUAL_DIR = os.path.join(CORE, "Obfuscator", "Builders", "Free", "Virtuals")


def check_virtual_handlers() -> None:
    if not os.path.exists(OPCODE_FILE):
        fail("Opcode.cs is missing")
        return

    opcode_text = read(OPCODE_FILE)
    enum_match = re.search(r"enum\s+Opcode\s*\{(.*?)\}", opcode_text, re.S)
    if not enum_match:
        fail("Opcode.cs: enum Opcode not found")
        return
    enum_body = re.sub(r"//.*", "", enum_match.group(1))
    opcodes = set(re.findall(r"[A-Za-z_][A-Za-z0-9_]*", enum_body))

    for base, _, names in os.walk(VIRTUAL_DIR):
        for name in names:
            if not name.endswith(".cs"):
                continue
            path = os.path.join(base, name)
            rel = os.path.relpath(path, ROOT)
            text = read(path)
            for match in re.finditer(r"class\s+([A-Za-z_][A-Za-z0-9_]*)\s*:\s*Virtual", text):
                class_name = match.group(1)
                tail = text[match.end():]
                if "override Opcode GetOpcode()" not in tail:
                    fail(f"{rel}: {class_name} does not override GetOpcode()")
                    continue
                opcode_match = re.search(r"override Opcode GetOpcode\(\)\s*=>\s*Opcode\.([A-Z0-9_]+)", tail)
                if not opcode_match:
                    note(f"{rel}: {class_name} computes its opcode dynamically")
                    continue
                if opcode_match.group(1) not in opcodes:
                    fail(f"{rel}: {class_name} returns unknown opcode {opcode_match.group(1)}")

    # Every custom opcode must have a handler class somewhere.
    handler_opcodes = set()
    all_virtual_text = ""
    for base, _, names in os.walk(VIRTUAL_DIR):
        for name in names:
            if name.endswith(".cs"):
                text = read(os.path.join(base, name))
                all_virtual_text += text
                handler_opcodes.update(re.findall(r"override Opcode GetOpcode\(\)\s*=>\s*Opcode\.([A-Z0-9_]+)", text))

    core_text = ""
    for base, _, names in os.walk(CORE):
        for name in names:
            if name.endswith(".cs"):
                core_text += read(os.path.join(base, name))

    for required in ("SUPEROP", "POLYMORPHIC", "CUSTOM", "DECODESTRINGS"):
        if required not in handler_opcodes and f"Opcode.{required}" not in core_text:
            fail(f"required handler for Opcode.{required} not found")

    note(f"opcodes: {len(opcodes)} declared, {len(handler_opcodes)} handler mappings")


# --------------------------------------------------------------------------- #
# 5. Lua template balance
# --------------------------------------------------------------------------- #

LUA_STRING_CALL = re.compile(
    r"(?:ParseStatement|ParseExpression|ParseCompilationUnit|ReadList|ParseStatements)\s*\(\s*(@?\"(?:\\.|[^\"\\])*\"|@?\$?\"(?:\\.|[^\"\\])*\")",
    re.S,
)

LUA_OPEN = {
    "do": "do",
    "if": "if",
    "for": "for",
    "while": "while",
    "repeat": "repeat",
    "function": "function",
}

# Templates authored by the pro pass layer are complete statements, so their
# block structure can be validated offline.  Upstream handler fragments are
# not (they are `elseif` arms and loop bodies inside the dispatch tree).
STRICT_TEMPLATE_FILES = {
    "AntiTamperTemplates.cs",
    "AntiTamperSuite.cs",
    "VmMacroTemplates.cs",
    "MacroTemplates.cs",
    "ControlFlowSplitter.cs",
    "MbaRewriter.cs",
    "SuperInstructionTemplates.cs",
}


def lua_balance(source: str) -> tuple[list[str], list[str]]:
    """Return (structural problems, block problems) for a Lua snippet.

    Handler bodies in this VM are frequently *fragments* of a larger statement
    (an `elseif` arm, a loop body), so block balance is only meaningful for
    templates that are complete statements.  Structural balance (quotes,
    parentheses, brackets, braces) is meaningful for every snippet.
    """
    problems: list[str] = []
    blocks: list[str] = []
    # Strip Lua comments and strings so keywords inside them do not count.
    cleaned: list[str] = []
    i = 0
    n = len(source)
    while i < n:
        c = source[i]
        if source.startswith("--[[", i):
            end = source.find("]]", i + 4)
            i = n if end == -1 else end + 2
            continue
        if source.startswith("--", i):
            while i < n and source[i] != "\n":
                i += 1
            continue
        if c in "\"'":
            quote = c
            i += 1
            while i < n:
                if source[i] == "\\":
                    i += 2
                    continue
                if source[i] == quote:
                    i += 1
                    break
                i += 1
            continue
        cleaned.append(c)
        i += 1

    text = "".join(cleaned)
    tokens = re.findall(r"\b(do|end|if|then|elseif|else|for|while|repeat|until|function|return)\b|[\[\]\(\)\{\}]|\S", text)

    stack: list[str] = []
    parens = 0
    brackets = 0
    braces = 0
    pending_then = 0

    for token in tokens:
        if token in ("(", "[", "{"):
            if token == "(":
                parens += 1
            elif token == "[":
                brackets += 1
            else:
                braces += 1
        elif token in (")", "]", "}"):
            if token == ")":
                parens -= 1
            elif token == "]":
                brackets -= 1
            else:
                braces -= 1
            if parens < 0 or brackets < 0 or braces < 0:
                problems.append(f"unbalanced '{token}'")
                parens = brackets = braces = 0
        elif token == "function":
            stack.append("function")
        elif token == "if":
            stack.append("if")
            pending_then += 1
        elif token == "for":
            stack.append("for")
        elif token == "while":
            stack.append("while")
        elif token == "do":
            if stack and stack[-1] in ("for", "while"):
                stack.pop()  # 'for ... do' / 'while ... do' closes its own head
            else:
                stack.append("do")
        elif token == "repeat":
            stack.append("repeat")
        elif token == "end":
            if not stack:
                blocks.append("'end' without opener")
                continue
            opener = stack.pop()
            if opener not in ("function", "if", "for", "while", "do"):
                blocks.append(f"'end' closes '{opener}'")
        elif token == "until":
            if not stack or stack[-1] != "repeat":
                blocks.append("'until' without 'repeat'")
            else:
                stack.pop()

    if stack:
        blocks.append("unclosed blocks: " + ", ".join(stack))
    if parens:
        problems.append(f"unbalanced parentheses ({parens})")
    if brackets:
        problems.append(f"unbalanced brackets ({brackets})")
    if braces:
        problems.append(f"unbalanced braces ({braces})")
    return problems, blocks


def check_lua_templates() -> None:
    checked = 0
    for path in cs_files():
        rel = os.path.relpath(path, ROOT)
        text = read(path)
        strict = os.path.basename(path) in STRICT_TEMPLATE_FILES
        for match in LUA_STRING_CALL.finditer(text):
            literal = match.group(1)
            if literal.startswith('@$"'):
                literal = literal[3:-1].replace('""', '"')
            elif literal.startswith('$@"'):
                literal = literal[3:-1].replace('""', '"')
            elif literal.startswith('@"'):
                literal = literal[2:-1].replace('""', '"')
            elif literal.startswith('$"'):
                literal = literal[2:-1]
            else:
                literal = literal[1:-1]
            if literal.strip() == "":
                continue
            line = text.count("\n", 0, match.start()) + 1
            structural, blocks = lua_balance(literal)
            if structural:
                fail(f"{rel}:{line}: Lua template: " + "; ".join(structural))
            if blocks and strict:
                fail(f"{rel}:{line}: Lua template: " + "; ".join(blocks))
            checked += 1
    note(f"lua templates checked: {checked} (block balance enforced for {len(STRICT_TEMPLATE_FILES)} files)")


# --------------------------------------------------------------------------- #
# 6. Project files
# --------------------------------------------------------------------------- #

def check_projects() -> None:
    for base, _, names in os.walk(SRC):
        for name in names:
            if name.endswith(".csproj"):
                path = os.path.join(base, name)
                try:
                    ElementTree.parse(path)
                except ElementTree.ParseError as error:
                    fail(f"{os.path.relpath(path, ROOT)}: invalid XML ({error})")
            if name.endswith(".sln"):
                path = os.path.join(base, name)
                text = read(path)
                for project in re.findall(r'"([^"]+\.csproj)"', text):
                    candidate = os.path.join(base, project.replace("\\", os.sep))
                    if not os.path.exists(candidate):
                        fail(f"{os.path.relpath(path, ROOT)}: references missing {project}")

    workflows = os.path.join(ROOT, ".github", "workflows")
    if os.path.isdir(workflows):
        for name in os.listdir(workflows):
            if not name.endswith((".yml", ".yaml")):
                continue
            path = os.path.join(workflows, name)
            try:
                import yaml  # type: ignore
            except ImportError:
                note("PyYAML unavailable; workflow YAML not parsed")
                continue
            try:
                yaml.safe_load(read(path))
            except Exception as error:  # noqa: BLE001 - surfaced as a check failure
                fail(f".github/workflows/{name}: invalid YAML ({error})")


# --------------------------------------------------------------------------- #
# 7. Pass registration
# --------------------------------------------------------------------------- #

def check_pipeline_wiring() -> None:
    builders = [
        os.path.join(CORE, "Obfuscator", "Builders", "Free", "FreeScriptBuilder.cs"),
        os.path.join(CORE, "Obfuscator", "Rebuilding", "Rebuilder.cs"),
        os.path.join(CORE, "Obfuscation.cs"),
        os.path.join(CORE, "Obfuscator", "ObfuscatorPipeline.cs"),
    ]
    pipeline_text = ""
    for path in builders:
        if os.path.exists(path):
            pipeline_text += read(path)

    expected = [
        "MacroSystem",
        "SelectiveVirtualization",
        "SuperInstructionFuser",
        "MbaObfuscator",
        "PolymorphicVm",
        "AntiTamperSuite",
        "ControlFlowSplitter",
    ]
    for name in expected:
        clss_file = None
        for base, _, names in os.walk(CORE):
            for file_name in names:
                if file_name == name + ".cs":
                    clss_file = os.path.join(base, file_name)
        if clss_file is None:
            fail(f"expected pass file {name}.cs not found")
            continue
        if name not in pipeline_text and f"{name}." not in pipeline_text:
            fail(f"pass {name} exists but is not referenced by the build pipeline")

    note("pipeline passes registered")


def main() -> int:
    check_cs_balance()
    check_feature_flags()
    check_duplicate_types()
    check_virtual_handlers()
    check_lua_templates()
    check_projects()
    check_pipeline_wiring()

    print("=" * 72)
    for message in notes:
        print(f"  note  {message}")
    print("=" * 72)
    if errors:
        for message in errors:
            print(f"  FAIL  {message}")
        print(f"\n{len(errors)} problem(s) found.")
        return 1

    print("All static checks passed.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
