r"""扫所有 [HarmonyPatch] 补丁类：把「补丁方法的参数名」与「目标方法的参数名」逐一对账。
Harmony 是**按参数名**绑定的 —— 名字对不上就会 `HarmonyException: Patching exception in method X`
（Parameter "xxx" not found in method），整类补丁静默失效（我们 ModEntry 里逐类 try/catch 会跳过它）。

用法： python .tmp\scan_patch_params.py [111|115|both]
"""
import os, re, subprocess, sys, functools

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "src", "Hooks")
ILSPY = os.path.join(ROOT, "tools", "dotnet", "dotnet.exe")
CLI = os.path.join(ROOT, "tools", "ilspy-cli", "bin", "Release", "net10.0", "ilspycli.dll")
REFS = {"111": os.path.join(ROOT, ".refs", "sts2_111.dll"),
        "115": os.path.join(ROOT, ".refs", "sts2_115.dll")}

SPECIAL = ("__instance", "__result", "__state", "__originalMethod", "__runOriginal",
           "__args", "__instance_", "__resultRef")


def find_cs():
    for base, _, files in os.walk(SRC):
        for f in files:
            if f.endswith(".cs"):
                yield os.path.join(base, f)


def balanced(s, i):
    """s[i] == '(' -> 返回 (内容, 右括号下标)"""
    depth = 0
    for j in range(i, len(s)):
        if s[j] == '(':
            depth += 1
        elif s[j] == ')':
            depth -= 1
            if depth == 0:
                return s[i + 1:j], j
    return None, i


def split_top(s):
    parts, depth, cur = [], 0, ""
    for ch in s:
        if ch in "([{<":
            depth += 1
        elif ch in ")]}>":
            depth -= 1
        if ch == "," and depth == 0:
            parts.append(cur)
            cur = ""
        else:
            cur += ch
    if cur.strip():
        parts.append(cur)
    return parts


def preprocess(text, symbols):
    """按目标版本裁掉 `#if/#elif/#else/#endif` 里不生效的分支（只认 STS2_xxx 这类符号）。"""
    out, stack = [], []          # stack: [(active, taken)]
    for line in text.splitlines():
        s = line.strip()
        if s.startswith("#if "):
            cond = any(sym in s for sym in symbols) if "STS2_" in s else True
            stack.append([cond, cond])
            continue
        if s.startswith("#elif "):
            if stack:
                cond = (not stack[-1][1]) and any(sym in s for sym in symbols)
                stack[-1][0] = cond
                stack[-1][1] = stack[-1][1] or cond
            continue
        if s.startswith("#else"):
            if stack:
                stack[-1][0] = not stack[-1][1]
                stack[-1][1] = True
            continue
        if s.startswith("#endif"):
            if stack:
                stack.pop()
            continue
        if all(fr[0] for fr in stack):
            out.append(line)
    return "\n".join(out)


def strip_comments(text):
    """去掉 // 与 /* */ 注释（字符串里的不动）—— 否则被注释掉的 [HarmonyPatch] 会被当成活的。"""
    out, i, n = [], 0, len(text)
    in_str = False
    while i < n:
        ch = text[i]
        if in_str:
            out.append(ch)
            if ch == "\\" and i + 1 < n:
                out.append(text[i + 1]); i += 2; continue
            if ch == '"':
                in_str = False
            i += 1
            continue
        if ch == '"':
            in_str = True
            out.append(ch); i += 1; continue
        if ch == "/" and i + 1 < n and text[i + 1] == "/":
            j = text.find("\n", i)
            i = n if j < 0 else j
            continue
        if ch == "/" and i + 1 < n and text[i + 1] == "*":
            j = text.find("*/", i + 2)
            i = n if j < 0 else j + 2
            continue
        out.append(ch)
        i += 1
    return "".join(out)


def depth_map(text):
    """每个字符位置对应的花括号深度（0 = 顶层 / 命名空间里）"""
    d, res = 0, []
    for ch in text:
        if ch == "}":
            d -= 1
        res.append(d)
        if ch == "{":
            d += 1
    return res


def parse_patch_classes(path, symbols=("STS2_111",)):
    """产出 (class_name, target_type, method_name, has_explicit_types, [(kind, [param_names])])"""
    text = strip_comments(preprocess(open(path, encoding="utf-8-sig", errors="replace").read(), symbols))
    depths = depth_map(text)
    # 先把注释与字符串里的属性噪音去掉（粗略）：只找 [HarmonyPatch( ... )] 的真实出现
    out = []
    for m in re.finditer(r"\[HarmonyPatch\s*\(", text):
        body, end = balanced(text, m.end() - 1)
        if body is None:
            continue
        # 只认「挂在类型上的」属性块：属性之后（跳过其它属性与修饰符）应该是 class/struct。
        # 挂在补丁方法上的那一片（MinionBossCardBlockPatch 那种写法）要跳过，否则会把 A 的目标
        # 和 B 的补丁方法错配成一对。
        tail = text[end + 1:end + 401]          # end 指向属性的 ')'，后面还剩一个 ']'
        if not re.match(r"^\]\s*(?:\[[^\]]*\]\s*)*(?:(?:public|private|internal|protected|static|sealed|"
                        r"abstract|partial|unsafe|new)\s+)*(?:class|struct)\s", tail):
            continue
        tm = re.search(r"typeof\s*\(\s*([^)]+?)\s*\)", body)
        target_type = tm.group(1).strip() if tm else None
        # 方法名：第二个字符串 / nameof(...)
        rest = body[tm.end():] if tm else body
        mm = re.search(r'nameof\s*\(\s*[^)]*?\.\s*([A-Za-z_][A-Za-z0-9_]*)\s*\)', rest)
        if not mm:
            mm = re.search(r'"([^"]+)"', rest)
        method = mm.group(1) if mm else None
        explicit = re.search(r"new\s*\[\s*\]|new\s+Type\s*\[|typeof\s*\(\s*Type", rest)
        # 顺带数一下 typeof( 的个数（>=3 说明写了参数类型数组）
        typeof_n = len(re.findall(r"typeof\s*\(", rest))
        has_types = bool(typeof_n >= 1) or bool(re.search(r"new\s+Type\s*\[", rest))

        # 找紧跟 attribute 的那个 class，再取它的方法
        cm = re.search(r"\b(?:class|struct)\s+([A-Za-z_][A-Za-z0-9_]*)", text[end:end + 4000])
        if not cm:
            continue
        cls = cm.group(1)
        # class 体
        brace = text.find("{", end + cm.end() - 1)
        if brace < 0:
            continue
        depth, i = 0, brace
        while i < len(text):
            if text[i] == "{":
                depth += 1
            elif text[i] == "}":
                depth -= 1
                if depth == 0:
                    break
            i += 1
        bodytxt = "\n".join(l for l in text[brace:i].splitlines() if not l.strip().startswith("#"))

        patches = []
        for pm in re.finditer(r"\b(Prefix|Postfix|Transpiler|Finalizer)\s*\(", bodytxt):
            args, _ = balanced(bodytxt, pm.end() - 1)
            if args is None:
                continue
            names = []
            for p in split_top(args):
                p = p.strip()
                if not p:
                    continue
                p = re.sub(r"^(ref|out|in)\s+", "", p)
                # 去掉默认值
                p = p.split("=")[0].strip()
                nm = re.findall(r"[A-Za-z_][A-Za-z0-9_]*", p)
                if nm:
                    names.append(nm[-1])
            patches.append((pm.group(1), names))
        out.append((cls, target_type, method, has_types, patches, os.path.basename(path)))
    return out


@functools.lru_cache(maxsize=None)
def members(ver, typename):
    r = subprocess.run([ILSPY, CLI, "members", REFS[ver], typename],
                       capture_output=True, text=True, encoding="utf-8", errors="replace")
    return r.stdout


def member_params(text, type_simple, method):
    """返回 {declaring_full_type: [param_names, ...]}（同一方法的多个重载各一项）"""
    res = {}
    cur = None
    for line in text.splitlines():
        if line.startswith("// ===== "):
            cur = line[len("// ===== "):].split(" (")[0].strip()
            continue
        if cur is None:
            continue
        m = re.match(r"\s*[MPF]\s+(.*?)\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(", line)
        if not m:
            continue
        if m.group(2) != method:
            continue
        args, _ = balanced(line, line.index("(", m.start(2)))
        names = []
        for p in split_top(args or ""):
            p = p.strip()
            if not p:
                continue
            p = re.sub(r"^(ref|out|in)\s+", "", p)
            nm = re.findall(r"[A-Za-z_][A-Za-z0-9_]*", p)
            if nm:
                names.append(nm[-1])
        res.setdefault(cur, []).append(names)
    return res


def main():
    vers = ["111", "115"] if len(sys.argv) < 2 else ([sys.argv[1]] if sys.argv[1] != "both" else ["111", "115"])
    SYMBOLS = {"111": ("STS2_111",), "113": ("STS2_111", "STS2_113"), "115": ("STS2_111", "STS2_113", "STS2_115")}

    problems = []
    n_total = 0
    for ver in vers:
        classes = []
        for p in find_cs():
            classes.extend(parse_patch_classes(p, SYMBOLS[ver]))
        n_total += len(classes)
        if ver == vers[0]:
            print(f"扫到 {len(classes)} 个 [HarmonyPatch] 属性块（目标 {ver}）")
        for cls, ttype, method, has_types, patches, fname in classes:
            if not ttype or not method or not patches:
                continue
            if ttype not in ("Creature", "Hook", "LocManager", "CardSelectCmd", "MonsterModel") and not ttype:
                continue
            txt = members(ver, ttype.split(".")[-1])
            found = {k: v for k, v in member_params(txt, ttype, method).items()
                     if k.split(".")[-1] == ttype.split(".")[-1]}
            if not found:
                continue  # 目标类型不在原版程序集里（别的模组的类）⇒ 跳过
            overloads = []
            for v in found.values():
                overloads.extend(v)
            if len(overloads) > 1 and not has_types:
                problems.append((ver, cls, ttype, method, fname,
                                 f"⚠ 目标有 {len(overloads)} 个重载但没写死参数类型数组 ⇒ AmbiguousMatch 风险"))
                continue
            if len(overloads) > 1:
                # 有显式类型数组时无法精确判断是哪一个重载：并集
                allnames = set()
                for ov in overloads:
                    allnames |= set(ov)
                target_names = allnames
            else:
                target_names = set(overloads[0])
            for kind, names in patches:
                for n in names:
                    if n.startswith("__") or n.startswith("___"):
                        continue
                    if n in SPECIAL:
                        continue
                    if n not in target_names:
                        problems.append((ver, cls, ttype, method, fname,
                                         f"✗ 参数名 '{n}' 不在目标方法参数里 ⇒ 整类补丁会挂不上"
                                         f"（目标参数：{', '.join(overloads[0])}）"))

    seen = set()
    for ver, cls, ttype, method, fname, msg in problems:
        key = (cls, method, msg.split("⇒")[0])
        if key in seen and ver == "111":
            pass
        print(f"[{ver}] {fname} · {cls} → {ttype}.{method}: {msg}")
        seen.add(key)
    print(f"\n合计问题 {len(problems)} 条（{', '.join(vers)}）")


if __name__ == "__main__":
    main()
