# -*- coding: utf-8 -*-
"""表格工具前端：读表器（加载到内存）+ 转表器（数据落盘）。

- txt 表格是唯一落盘数据源；「excel 数据」指读表器从 txt 解析后驻留在内存中的
  表格数据——不落盘、不生成持久 xlsx（预览用的临时 xlsx 仅存在于系统临时目录）；
- 列表展示 txt 表格目录下的全部 txt 表格，双击 = 加载到内存 + 生成临时 xlsx
  并用系统默认程序打开（Excel/WPS 里可预览修改，Ctrl+S 保存回临时文件）；
- 「保存修改」= 逐个把内存中的 excel 数据写回对应 txt，写完即删除该 excel 数据
  （内存条目与临时文件），随后转表器把全部 txt 转为 lua 脚本；
- 关闭工具时若有未保存的 excel 数据，弹窗提醒；确认关闭则清空全部 excel 数据；
- 工具执行中遇到文件被占用等错误时，弹窗警告。

用法：
    python gui.py                # 开发运行
    dist/表格工具/表格工具.exe   # 打包后运行（见 build.py）
"""

import os
import sys
import tempfile
import traceback
from datetime import datetime
import tkinter as tk
from tkinter import messagebox, ttk
from pathlib import Path

import converter
import reader
import writer
from settings import load_paths
from tablefmt import TableToolError


class TableToolApp:
    def __init__(self, root):
        self.paths = load_paths()
        # 目录不存在时自动创建（excel 数据只在内存，无持久目录）
        for key in ("txt", "lua"):
            self.paths[key].mkdir(parents=True, exist_ok=True)

        self.root = root
        self.excel_data = {}  # txt 路径(str) -> {"xlsx": 临时文件路径, "name": 文件名}
        root.title("表格工具")
        root.geometry("640x420")
        root.protocol("WM_DELETE_WINDOW", self.on_close)

        bar = ttk.Frame(root)
        bar.pack(fill="x", padx=8, pady=(8, 4))
        ttk.Button(bar, text="刷新列表", command=self.refresh).pack(side="left")
        ttk.Button(bar, text="保存修改", command=self.save_all).pack(side="right")

        ttk.Label(
            root,
            text=f"txt 表格列表（{self.paths['txt']}）——双击加载到内存并打开预览",
        ).pack(anchor="w", padx=8)
        self.listbox = tk.Listbox(root)
        self.listbox.pack(fill="both", expand=True, padx=8, pady=4)
        self.listbox.bind("<Double-Button-1>", self.on_double_click)

        self.status = tk.StringVar(value="就绪")
        ttk.Label(root, textvariable=self.status, relief="sunken", anchor="w").pack(
            fill="x", side="bottom"
        )

        self.refresh()

    # ---------- 界面基础 ----------

    def refresh(self):
        """扫描 txt 表格目录，以列表展示全部 txt 表格。"""
        self.listbox.delete(0, "end")
        txt_dir = self.paths["txt"]
        for p in sorted(txt_dir.rglob("*.txt")):
            self.listbox.insert("end", p.relative_to(txt_dir).as_posix())
        self.status.set(f"就绪：共 {self.listbox.size()} 个 txt 表格，"
                        f"{len(self.excel_data)} 个已加载待保存")

    def _selected(self):
        sel = self.listbox.curselection()
        if not sel:
            return None
        return self.paths["txt"] / self.listbox.get(sel[0])

    def _run(self, desc, func, *args):
        """执行工具操作：完成更新状态栏，出错弹窗警告。"""
        try:
            result = func(*args)
        except (TableToolError, PermissionError) as e:
            messagebox.showwarning("表格工具 - 警告", str(e))
            self.status.set(f"失败：{desc}")
            return None
        self.status.set(f"完成：{desc}")
        return result

    # ---------- 操作 ----------

    def on_double_click(self, _event):
        """双击列表项：读表器解析 txt 到内存，并生成临时 xlsx 打开预览。"""
        src = self._selected()
        if src is None:
            return
        rel = src.relative_to(self.paths["txt"])
        dst = Path(tempfile.gettempdir()) / "表格工具" / rel.with_suffix(".xlsx")
        n = self._run(f"读表器 {src.name}", reader.txt_to_xlsx, src, dst)
        if n is None:
            return
        # excel 数据驻留内存：记录 来源txt ↔ 临时xlsx 的对应关系
        self.excel_data[str(src)] = {"xlsx": dst, "name": src.name}
        self.status.set(f"已加载 {src.name}（{n} 个表格）→ 已打开预览，"
                        f"待保存 {len(self.excel_data)} 个")
        try:
            os.startfile(dst)  # Windows：以默认程序（Excel/WPS）打开预览
        except OSError as e:
            messagebox.showwarning("表格工具", f"xlsx 已生成但打开失败：\n{dst}\n\n{e}")

    def save_all(self):
        """保存修改：逐个把内存中的 excel 数据写回对应 txt（写完删掉该数据），
        随后转表器把全部 txt 转为 lua 脚本。"""
        if not self.excel_data:
            if not messagebox.askyesno(
                "保存修改", "没有待保存的 excel 数据。\n将仅执行转表器（全部 txt → lua）。继续？"
            ):
                return
        elif not messagebox.askyesno(
            "保存修改",
            f"将把 {len(self.excel_data)} 个 excel 数据写回 txt（写完即删除），"
            "再转表器：全部 txt → lua。\n继续？",
        ):
            return

        txt_dir, lua_dir = self.paths["txt"], self.paths["lua"]

        def job():
            parts = []
            # 第一步：excel 数据 → txt（每写一个就删掉该 excel 数据）
            saved = 0
            for txt_key, entry in list(self.excel_data.items()):
                writer.xlsx_to_txt(entry["xlsx"], Path(txt_key))
                xlsx_file = Path(entry["xlsx"])
                if xlsx_file.exists():
                    xlsx_file.unlink()  # 删掉该 excel 数据（临时文件）
                del self.excel_data[txt_key]
                saved += 1
            if saved:
                parts.append(f"excel 数据 → txt：{saved} 个（已删除对应 excel 数据）")
            # 第二步：转表器（全部 txt → lua）
            n = 0
            for p in sorted(txt_dir.rglob("*.txt")):
                dst = lua_dir / p.relative_to(txt_dir).with_suffix(".lua")
                converter.txt_to_lua(p, dst)
                n += 1
            parts.append(f"转表器：{n} 个 txt → lua 脚本")
            return "；".join(parts)

        summary = self._run("保存修改", job)
        if summary:
            messagebox.showinfo("表格工具", f"保存修改完成：\n{summary}")
            self.refresh()

    def on_close(self):
        """关闭工具：有未保存的 excel 数据则弹窗提醒，确认后清空全部数据。"""
        if self.excel_data:
            names = "、".join(e["name"] for e in self.excel_data.values())
            if not messagebox.askyesno(
                "未保存的表格数据",
                f"以下 excel 数据尚未保存到 txt：\n{names}\n\n"
                "确定关闭并丢弃这些数据？",
            ):
                return  # 取消关闭，可回去点「保存修改」
            # 清空全部 excel 数据（含临时预览文件）
            for entry in self.excel_data.values():
                xlsx_file = Path(entry["xlsx"])
                if xlsx_file.exists():
                    xlsx_file.unlink()
            self.excel_data.clear()
        self.root.destroy()


class _Tee:
    """多路输出：None 流跳过（windowed 模式下 stdout/stderr 为 None）。"""

    def __init__(self, *streams):
        self._streams = [st for st in streams if st is not None]

    def write(self, s):
        for st in self._streams:
            try:
                st.write(s)
            except Exception:
                pass
        return len(s)

    def flush(self):
        for st in self._streams:
            try:
                st.flush()
            except Exception:
                pass


def _setup_logging():
    """日志目录：tools/表格工具/logs/，每次启动一个带时间戳的日志文件。
    工具模块的全部 print（读表器/转表器/配表器警告）与未处理异常都进这里。"""
    # PyInstaller onefile 下 __file__ 在临时解压目录（退出即删），要用 exe 所在目录
    app_dir = Path(sys.executable).parent if getattr(sys, "frozen", False) else Path(__file__).resolve().parent
    log_dir = app_dir / "logs"
    log_dir.mkdir(exist_ok=True)
    log_path = log_dir / f"log_{datetime.now():%Y%m%d_%H%M%S}.log"
    f = open(log_path, "a", encoding="utf-8")
    f.write(f"===== 会话开始 {datetime.now():%Y-%m-%d %H:%M:%S} =====" + chr(10))
    # windowed 打包时 stdout/stderr 为 None：只写文件；开发运行时同时进控制台
    sys.stdout = _Tee(sys.stdout, f)
    sys.stderr = _Tee(sys.stderr, f)
    return log_path


def main():
    log_path = _setup_logging()
    print(f"[日志] {log_path}")

    root = tk.Tk()
    TableToolApp(root)

    # 全局兜底：任何未处理异常弹窗报错并写日志，绝不带崩窗口
    def _report(exc_type, exc_value, exc_tb):
        tb = "".join(traceback.format_exception(exc_type, exc_value, exc_tb))
        sys.stderr.write(tb)  # 进日志文件
        messagebox.showerror("表格工具 - 未处理异常", tb)
    root.report_callback_exception = _report

    root.mainloop()


if __name__ == "__main__":
    main()
