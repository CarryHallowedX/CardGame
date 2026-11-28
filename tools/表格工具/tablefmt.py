# -*- coding: utf-8 -*-
"""txt 表格格式的共享解析与序列化模块。

格式约定（见《基建策划案》2.策划基建）：
- 表格统一由 txt 存储，[表格名] 标记单独占一行，其下各行属于该表格；
- 每行描述一个字段（一列数据），独立内容用制表符 \\t 隔开；
- 两个制表符之间没有数据，则该单元格为空；
- 每行前 4 个单元格依次为：字段变量名、字段名（中文）、字段描述、字段类型；
  其后所有单元格为字段内容（按列存储，行序即数据行序）；
- 除字段变量名外，其余单元格都允许为空；
- 每个表格的数据必须有一列 id 字段（主键）。
"""

from dataclasses import dataclass, field
from pathlib import Path


class TableToolError(Exception):
    """表格工具的业务错误（文件被占用、格式错误等），前端据此弹窗警告。"""


def busy_msg(path, action):
    """文件被占用（如被 Excel 打开）时的统一提示。"""
    return (
        f"文件被占用，无法{action}：\n{path}\n\n"
        "请关闭正在使用该文件的程序（如 Excel、编辑器）后重试。"
    )


def _raise_if_busy(e, path, action):
    """把 PermissionError / 共享冲突(13) / 锁冲突(33) 统一转为文件占用提示。"""
    if isinstance(e, PermissionError) or e.errno in (13, 33):
        raise TableToolError(busy_msg(path, action)) from e
    raise e


def read_bytes_guard(path):
    """读取文件字节，被占用时抛 TableToolError。"""
    try:
        return Path(path).read_bytes()
    except OSError as e:
        _raise_if_busy(e, path, "读取")


def write_text_guard(path, text):
    """写入 utf-8 文本，被占用时抛 TableToolError。"""
    try:
        Path(path).write_text(text, encoding="utf-8")
    except OSError as e:
        _raise_if_busy(e, path, "写入")


@dataclass
class Field:
    """一个字段（一列数据）：表头 4 项 + 按列存储的内容。"""

    name: str   # 字段变量名（必填）
    zh_name: str = ""    # 字段名（中文）
    desc: str = ""       # 字段描述
    type: str = ""       # 字段类型
    contents: list = field(default_factory=list)  # 字段内容，行序即数据行序


@dataclass
class Table:
    """一张表：表格名 + 表头（字段列表）。"""

    name: str
    fields: list = field(default_factory=list)

    def row_count(self):
        """数据行数 = 各字段内容长度的最大值。"""
        return max((len(f.contents) for f in self.fields), default=0)

    def find_field(self, name):
        """按字段变量名查找字段（忽略大小写），找不到返回 None。"""
        for f in self.fields:
            if f.name.lower() == name.lower():
                return f
        return None


def _decode(raw: bytes) -> str:
    """按 utf-8（含 BOM）→ gbk 依次尝试解码。"""
    for enc in ("utf-8-sig", "gbk"):
        try:
            return raw.decode(enc)
        except UnicodeDecodeError:
            continue
    raise ValueError("无法识别文件编码（尝试过 utf-8 / gbk）")


def parse_txt(path) -> list:
    """解析 txt 表格文件，返回 Table 列表。"""
    text = _decode(read_bytes_guard(path))
    tables = []
    cur = None
    for lineno, line in enumerate(text.splitlines(), 1):
        stripped = line.strip()
        if not stripped:
            continue  # 空行跳过
        if stripped.startswith("[") and stripped.endswith("]"):
            # [表格名] 标记单独占一行，开启一张新表
            cur = Table(name=stripped[1:-1].strip())
            tables.append(cur)
            continue
        if cur is None:
            raise SystemExit(f"[错误] {path} 第{lineno}行：不属于任何 [表格] 段落")
        cells = [c.strip() for c in line.split("\t")]
        if not cells[0]:
            raise SystemExit(f"[错误] {path} 第{lineno}行：缺少字段变量名")
        f = Field(
            name=cells[0],
            zh_name=cells[1] if len(cells) > 1 else "",
            desc=cells[2] if len(cells) > 2 else "",
            type=cells[3] if len(cells) > 3 else "",
        )
        f.contents = cells[4:]
        cur.fields.append(f)
    return tables


def dump_txt(tables) -> str:
    """把 Table 列表序列化为 txt 表格格式（配表器的输出）。"""
    lines = []
    for t in tables:
        lines.append(f"[{t.name}]")
        for f in t.fields:
            cells = [f.name, f.zh_name, f.desc, f.type] + f.contents
            lines.append("\t".join(cells))
    return "\n".join(lines) + "\n"


def collect_inputs(inputs, ext):
    """收集输入文件：支持文件或目录（目录递归，保持相对目录结构）。

    返回 [(根目录, 文件路径)]，供输出目录镜像分类存储使用。
    """
    files = []
    for p in inputs:
        path = Path(p)
        if path.is_dir():
            files.extend((path, f) for f in sorted(path.rglob(f"*{ext}")))
        elif path.is_file() and path.suffix.lower() == ext:
            files.append((path.parent, path))
        else:
            raise SystemExit(f"[错误] 输入不是 {ext} 文件或目录：{path}")
    if not files:
        raise SystemExit("[错误] 没有找到任何输入文件")
    return files


def resolve_output(out, root, src, suffix):
    """解析输出路径：-o 为目录时按相对根目录的结构镜像存放（分类存储），
    与根目录无相对关系的文件平铺放入。"""
    if out is None:
        return src.with_suffix(suffix)
    out_path = Path(out)
    if out_path.name.endswith(suffix):  # 指定了具体输出文件（后缀可含双扩展 .lua.txt）
        return out_path
    try:
        rel = src.relative_to(root)
    except ValueError:
        rel = Path(src.name)
    return out_path / rel.with_suffix(suffix)
