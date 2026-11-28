# -*- coding: utf-8 -*-
"""表格工具打包脚本：把前端和三个工具打包为单个独立可执行程序。

用法：
    python build.py

产物（直接生成在本目录，挪到任意位置均可直接使用）：
    表格工具.exe    单文件，双击即用
    config.ini      路径配置，必须与 exe 同目录
保留本脚本以便后续重新打包。
"""

import importlib.util
import shutil
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
APP_NAME = "表格工具"
BUILD_DIR = HERE / "_build"  # 中间产物目录，打包后删除


def ensure_pyinstaller():
    if importlib.util.find_spec("PyInstaller") is None:
        print("[打包] 未安装 PyInstaller，正在安装……")
        subprocess.run(
            [sys.executable, "-m", "pip", "install", "pyinstaller"], check=True
        )


def ensure_config():
    """保证 exe 旁边有 config.ini（缺失时按默认配置生成）。"""
    ini = HERE / "config.ini"
    if not ini.exists():
        from settings import DEFAULT_INI
        ini.write_text(DEFAULT_INI, encoding="utf-8")
        print(f"[打包] 已生成默认 {ini}")


def main():
    ensure_pyinstaller()
    ensure_config()
    cmd = [
        sys.executable, "-m", "PyInstaller",
        "--noconfirm", "--clean",
        "--windowed",            # GUI 程序，不弹控制台
        "--onefile",             # 单文件模式：只产出一个 exe
        "--name", APP_NAME,
        "--distpath", str(HERE),         # exe 直接输出到本目录
        "--workpath", str(BUILD_DIR),
        "--specpath", str(BUILD_DIR),
        "gui.py",
    ]
    print("[打包]", " ".join(cmd))
    subprocess.run(cmd, check=True, cwd=HERE)

    shutil.rmtree(BUILD_DIR, ignore_errors=True)  # 清理中间产物
    print(f"[打包] 完成：{HERE / (APP_NAME + '.exe')}")
    print(f"[打包] 配置文件：{HERE / 'config.ini'}（与 exe 同目录即可使用）")


if __name__ == "__main__":
    main()
