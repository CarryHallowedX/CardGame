# -*- coding: utf-8 -*-
"""转表器：把 txt 表格转换为 lua 脚本。

用法：
    python converter.py <txt文件或目录> [-o 输出目录]

规则（见《基建策划案》2.策划基建）：
- 表格名映射为 lua 的标识符：lua 标识符仅允许 ASCII，中文字符按拼音转写
  （需 pypinyin，缺失时退化为 _），首字母大写（同时避开全小写的 lua 关键字）；
  字段成员名 = "表格名_字段变量名"（与伪代码一致）；转写后冲突会报错提示改名；
- 读取字段类型判断存储类型：除非标记了 int，否则都按 string 存储；
- 字段值统一为数组（伪代码中的 [1]、["无"]）；单元格支持多值（含分隔符即为二维）：
  ',' 分隔数组内值（金币,宝石 → {{"金币","宝石"}}），';' 分隔多个数组
  （1,2,3;4,5,6 → {{"1","2","3"},{"4","5","6"}}），无分隔符为一维单元素，见 split_cell；
- 例外：id 字段（主键）直接存值不套数组（id = 1 而非 id = {1}），
  主键单值语义，不参与多值分割；某行 id 为空则报错；
- 每个表格的数据必须有一列 id 字段；
- 一个 txt 生成一个 lua 模块：每张表为一个按行序排列的数组
  （lua 数组天然以 1 起计数且有序，go 版的 map/切片双结构在 lua 中
  合并为一个，第 i 行即 表名[i]），文件末尾 return 全部表格。

输出目录默认取 config.ini 的 lua_tables；文件被占用时抛 TableToolError
（命令行打印错误，前端弹窗警告）。
"""

import argparse
import re
import subprocess
from pathlib import Path

try:  # 中文转拼音，仅影响标识符可读性，缺失时退化为 _
    from pypinyin import lazy_pinyin
except ImportError:
    lazy_pinyin = None

from settings import load_paths
from tablefmt import (
    TableToolError, collect_inputs, parse_txt, resolve_output, write_text_guard,
)

# ---------------------------------------------------------------------------
# 单元格多值语法（《基建策划案》2.策划基建）：
#   ',' 分隔数组内值；';' 分隔多个数组（二维）。见 split_cell。
# ---------------------------------------------------------------------------
ARRAY_ROW_SEP = ";"   # 二维分隔：数组与数组之间
ARRAY_COL_SEP = ","   # 一维分隔：数组内值之间


def split_cell(raw):
    """把单元格内容拆分为字段值（元素为字符串，或字符串数组——含分隔符时为二维）。

    - 空单元格：[]（空数组，该行数据为空）
    - 无分隔符：{"v"}（一维单元素数组）
    - 含 ','（无 ';'）: 二维 {{"a","b","c"}}——被 ',' 分割的部分是一个整体数组，
      外层再包一维
    - 含 ';': 二维 {{"a","b"},{"c","d"}}，';' 分隔数组（段两端空白忽略），
      ',' 分隔数组内值
    """
    if raw == "":
        return []
    if ARRAY_ROW_SEP in raw:
        return [_split_row(seg.strip()) for seg in raw.split(ARRAY_ROW_SEP)]
    if ARRAY_COL_SEP in raw:
        return [_split_row(raw)]  # 一段也是一个数组：整体再包一维
    return [raw]


def _split_row(seg):
    """拆分一个数组段：含 ',' 为多值，否则单元素。"""
    if ARRAY_COL_SEP in seg:
        return [part.strip() for part in seg.split(ARRAY_COL_SEP)]
    return [seg]


# lua 字面量转义表（不用 json 转义：\uXXXX 在 lua 5.2 及以下不可用等）
_LUA_ESCAPES = {
    "\\": "\\\\", '"': '\\"', "'": "\\'",
    "\a": "\\a", "\b": "\\b", "\f": "\\f",
    "\n": "\\n", "\r": "\\r", "\t": "\\t", "\v": "\\v",
}


def lua_str(s):
    """字符串转为 lua 字面量，如 "无"。"""
    out = ['"']
    for ch in s:
        esc = _LUA_ESCAPES.get(ch)
        if esc:
            out.append(esc)
        elif ord(ch) < 0x20 or ord(ch) == 0x7F:
            out.append(f"\\{ord(ch):03d}")  # lua 的十进制转义
        else:
            out.append(ch)
    out.append('"')
    return "".join(out)


def _to_ascii(name):
    """名字中的非 ASCII 字符转为拼音（需 pypinyin），无拼音可用时退化为 _。

    lua 标识符仅允许 ASCII，而 go 版允许中文标识符，故此处做转写。
    """
    out = []
    for ch in name:
        if re.match(r"[0-9A-Za-z_]", ch):
            out.append(ch)
        else:
            s = "".join(lazy_pinyin(ch)) if lazy_pinyin is not None else ""
            if s and s != ch and s.isascii():
                out.append(s[0].upper() + s[1:])
            else:
                out.append("_")
    return "".join(out)


def lua_ident(name):
    """表格名/字段名转为合法 lua 标识符（仅 ASCII，首字母大写避开全小写的 lua 关键字）。"""
    name = _to_ascii(name)
    if not name or name.strip("_") == "":
        name = "X" if not name else name + "X"
    if name[0].isdigit():
        name = "T" + name
    return name[0].upper() + name[1:]


def _field_is_int(f):
    """存储类型判断：除非标记了 int，否则都按 string 存储。"""
    return f.type.strip().lower() == "int"


def _field_is_id(f):
    """id 字段（主键）判断：忽略大小写。主键直接存值不套数组。"""
    return f.name.lower() == "id"


def _member_name(table_name, f):
    """字段成员名 = 表格名_字段变量名。"""
    return lua_ident(f"{table_name}_{f.name}")


def _field_comment(f):
    parts = [p for p in (f.zh_name, f.desc) if p]
    return " / ".join(parts)


def _value_literal(t, f, i):
    """第 i 行（0 起）该字段的 lua 字面量。

    id 字段（主键）直接存值：如 1、"xxx"，不套数组、不做多值分割；
    其余字段为数组字面量：无分隔符为一维单元素 {"无"}；
    含分隔符为二维（数组的数组）：金币,宝石 → {{"金币","宝石"}}，
    1,2,3;4,5,6 → {{"1","2","3"},{"4","5","6"}}。
    """
    raw = f.contents[i] if i < len(f.contents) else ""
    if _field_is_id(f):
        if raw == "":
            raise SystemExit(
                f"[错误] 表格 {t.name} 字段 {f.name} 第 {i + 1} 行：主键 id 不能为空"
            )
        if _field_is_int(f):
            try:
                return str(int(raw))
            except ValueError:
                raise SystemExit(
                    f"[错误] 表格 {t.name} 字段 {f.name} 第 {i + 1} 行："
                    f"内容“{raw}”不是合法 int"
                )
        return lua_str(raw)
    return _array_literal(t, f, i, split_cell(raw))


def _array_literal(t, f, i, parts):
    """把 split_cell 的结果转成 lua 数组字面量（parts 元素为 str 或 str 数组）。"""

    def one(v):
        if _field_is_int(f):
            try:
                return str(int(v))
            except ValueError:
                raise SystemExit(
                    f"[错误] 表格 {t.name} 字段 {f.name} 第 {i + 1} 行："
                    f"内容“{v}”不是合法 int"
                )
        return lua_str(v)

    if parts and isinstance(parts[0], list):  # 二维：数组的数组
        rows = ", ".join("{" + ", ".join(one(v) for v in row) + "}" for row in parts)
        return "{" + rows + "}"
    return "{" + ", ".join(one(v) for v in parts) + "}"


def _row_literal(t, i):
    parts = [f"{_member_name(t.name, f)} = {_value_literal(t, f, i)}" for f in t.fields]
    return "{" + ", ".join(parts) + "}"


def _emit_table(t, src_name):
    """生成一张表格的全部 lua 代码。"""
    if not t.fields:
        print(f"[警告] 表格 {t.name} 没有任何字段，跳过")
        return None
    if t.find_field("id") is None:
        raise SystemExit(f"[错误] 表格 {t.name} 缺少 id 字段（每个表格必须有一列 id）")
    # 字段成员名转写后可能冲突（字段重名，或中文按拼音转写撞名）
    members = [_member_name(t.name, f) for f in t.fields]
    dups = sorted({m for m in members if members.count(m) > 1})
    if dups:
        raise SystemExit(
            f"[错误] 表格 {t.name}：字段 lua 名重复 {dups}"
            "（字段重名或中文转写后冲突），请修改字段名区分"
        )

    tname = lua_ident(t.name)
    # 字段说明块（go 版对应行结构体的成员注释）
    out = [
        f"-- {tname} 表格 {t.name}（{src_name}）的全部数据，按行序排列（1 起），第 i 行即 {tname}[i]。",
        "-- 字段说明：",
    ]
    for f in t.fields:
        ty = "int" if _field_is_int(f) else "string"
        if _field_is_id(f):
            ty += "（直接存值）"
        line = f"--   {_member_name(t.name, f)} = {ty}"
        c = _field_comment(f)
        if c:
            line += f" / {c}"
        out.append(line)

    out.append(f"local {tname} = {{")
    for i in range(t.row_count()):
        out.append(f"\t{_row_literal(t, i)},")
    out.append("}")
    return tname, "\n".join(out)


def gen_lua(tables, src_name):
    """生成整个 txt 对应的 lua 脚本内容。"""
    # 表格名转写后可能冲突（同名表格，或中文按拼音转写撞名）
    name_map = {}
    for t in tables:
        if not t.fields:
            continue
        tname = lua_ident(t.name)
        if tname in name_map:
            raise SystemExit(
                f"[错误] {src_name}：表格“{t.name}”与“{name_map[tname]}”的 lua 名都是 "
                f"{tname}（表格重名或中文转写后冲突），请修改表格名区分"
            )
        name_map[tname] = t.name
    blocks = [b for b in (_emit_table(t, src_name) for t in tables) if b]
    if not blocks:
        raise SystemExit(f"[错误] {src_name} 没有生成任何 lua 代码")
    header = (
        f"-- Code generated by tools/converter.py from {src_name}. DO NOT EDIT.\n"
        "-- 由 txt 表格生成，请勿手改；修改表格后重新运行转表器。\n"
    )
    ret = "return {\n" + "".join(f"\t{name} = {name},\n" for name, _ in blocks) + "}"
    return header + "\n" + "\n\n".join(code for _, code in blocks) + "\n\n" + ret + "\n"


def _stylua(dst):
    """用 stylua 规范化生成代码（工具链缺失时跳过，不影响正确性）。"""
    try:
        subprocess.run(
            ["stylua", str(dst)],
            check=True, capture_output=True, timeout=30,
        )
    except (OSError, subprocess.SubprocessError) as e:
        print(f"[警告] stylua 规范化失败（不影响代码正确性）：{e}")


def txt_to_lua(src, dst):
    """单个 txt → 单个 lua 脚本，返回表格数量。"""
    tables = parse_txt(src)
    dst = Path(dst)
    dst.parent.mkdir(parents=True, exist_ok=True)
    write_text_guard(dst, gen_lua(tables, Path(src).name))
    _stylua(dst)
    return len(tables)


def main():
    ap = argparse.ArgumentParser(description="转表器：txt 表格 → lua 脚本")
    ap.add_argument("inputs", nargs="+", help="txt 表格文件或目录")
    ap.add_argument("-o", "--out", help="输出目录（默认取 config.ini 中 lua_tables）")
    args = ap.parse_args()

    try:
        files = collect_inputs(args.inputs, ".txt")
        out = args.out or str(load_paths()["lua"])
        for root, src in files:
            tables = parse_txt(src)
            if not tables:
                print(f"[警告] {src} 没有任何 [表格]，跳过")
                continue
            dst = resolve_output(out, root, src, ".lua")
            dst.parent.mkdir(parents=True, exist_ok=True)
            write_text_guard(dst, gen_lua(tables, src.name))
            _stylua(dst)
            print(f"[转表器] {src} -> {dst}（{len(tables)} 个表格）")
    except TableToolError as e:
        raise SystemExit(f"[错误] {e}")


if __name__ == "__main__":
    main()
