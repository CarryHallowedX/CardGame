# -*- coding: utf-8 -*-
"""读取 config.ini，解析 txt/excel/lua 表格目录的绝对路径。

config.ini 与本脚本同目录（打包后与 exe 同目录），记录：
- base：工程根目录，留空时自动向上查找含工程标记（Assets / ProjectSettings /
  project.godot / go.mod）的目录，找不到再退回"config.ini 的上三级目录"；
- txt_tables / excel_tables / lua_tables：三类表格的位置（相对 base）。
"""

import configparser
import sys
from pathlib import Path

from tablefmt import TableToolError

# config.ini 缺省内容（文件缺失时自动生成）
DEFAULT_INI = """[paths]
; base 为工程根目录，留空表示自动向上查找（含 Assets / ProjectSettings 等工程标记的目录）
; 以下三个路径相对 base，分别是 txt 表格 / excel 表格 / lua 表格脚本的位置
base =
txt_tables = Tables/txt
excel_tables = Tables/excel
lua_tables = Assets/Lua/Tables
"""


def _config_path() -> Path:
    """开发运行时取脚本同目录；PyInstaller 打包后取 exe 同目录。"""
    if getattr(sys, "frozen", False):
        return Path(sys.executable).parent / "config.ini"
    return Path(__file__).resolve().parent / "config.ini"


def _default_root(start: Path) -> Path:
    """从 start 向上查找工程根目录（Unity / Godot / Go 任一标记）。"""
    for d in [start, *start.parents]:
        if (
            (d / "Assets").exists()
            or (d / "ProjectSettings").exists()
            or (d / "project.godot").exists()
            or (d / "go.mod").exists()
        ):
            return d
    return start.parent.parent.parent  # 兜底：上三级


def load_paths() -> dict:
    """返回 {'root': Path, 'txt': Path, 'excel': Path, 'lua': Path}。"""
    ini = _config_path()
    if not ini.exists():
        ini.write_text(DEFAULT_INI, encoding="utf-8")
        print(f"[提示] 已生成默认配置 {ini}")
    cp = configparser.ConfigParser()
    cp.read(ini, encoding="utf-8")
    base = cp.get("paths", "base", fallback="").strip()
    if base:
        root = (ini.parent / base).resolve()
    else:
        root = _default_root(ini.parent)

    def get(key, default):
        return (root / cp.get("paths", key, fallback=default).strip()).resolve()

    return {
        "root": root,
        "txt": get("txt_tables", "Tables/txt"),
        "excel": get("excel_tables", "Tables/excel"),
        "lua": get("lua_tables", "Assets/Lua/Tables"),
    }
