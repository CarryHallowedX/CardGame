# -*- coding: utf-8 -*-
"""读表器：读取 txt 表格，并以 Excel 格式展示。

用法：
    python reader.py <txt文件或目录> [-o 输出xlsx路径或目录]

规则（见《基建策划案》2.策划基建）：
- txt 中每个 [表格名] 标记下的内容，在 Excel 中单独分一个 sheet 展示；
- 每个字段占一列，前 4 行依次为：字段变量名、字段名（中文）、字段描述、字段类型，
  第 5 行起为字段内容；
- 整张表格以 Excel 数字格式"文本"展示，避免数字被 Excel 自动转换；
- 前 4 行标绿并加上边框。

输出目录默认取 config.ini 的 excel_tables；文件被占用时抛 TableToolError
（命令行打印错误，前端弹窗警告）。
"""

import argparse
from pathlib import Path

from openpyxl import Workbook
from openpyxl.styles import Alignment, Border, PatternFill, Side
from openpyxl.utils import get_column_letter

from settings import load_paths
from tablefmt import TableToolError, busy_msg, collect_inputs, parse_txt, resolve_output

HEADER_FILL = PatternFill("solid", fgColor="C6EFCE")  # 前 4 行标绿
HEADER_BORDER = Border(
    left=Side(style="thin"), right=Side(style="thin"),
    top=Side(style="thin"), bottom=Side(style="thin"),
)  # 表头边框


def _sheet_name(name, used):
    """表格名转为合法且不重复的 sheet 名。"""
    clean = "".join(c if c not in ":\\/?*[]" else "_" for c in name) or "sheet"
    clean = clean[:31]
    base, n = clean, 2
    while clean.lower() in used:
        suffix = f"_{n}"
        clean = base[: 31 - len(suffix)] + suffix
        n += 1
    used.add(clean.lower())
    return clean


def write_xlsx(tables, out_path):
    """把 Table 列表写成一个 xlsx：每个表格一个 sheet。"""
    wb = Workbook()
    wb.remove(wb.active)
    used = set()
    for t in tables:
        ws = wb.create_sheet(title=_sheet_name(t.name, used))
        for col_idx, f in enumerate(t.fields, 1):
            # 每个字段占一列：前 4 行表头 + 第 5 行起的内容
            lines = [f.name, f.zh_name, f.desc, f.type] + f.contents
            for row_idx, value in enumerate(lines, 1):
                c = ws.cell(row=row_idx, column=col_idx, value=value)
                c.number_format = "@"  # 整张表格以"文本"数字格式展示
                c.alignment = Alignment(vertical="center")
                if row_idx <= 4:
                    c.fill = HEADER_FILL  # 前 4 行标绿
                    c.border = HEADER_BORDER  # 加边框
        ws.freeze_panes = "A5"
        for col_idx in range(1, len(t.fields) + 1):
            ws.column_dimensions[get_column_letter(col_idx)].width = 14
    if not wb.sheetnames:
        # 空 txt（没有任何 [表格]）也要产出可编辑的 xlsx：openpyxl 不允许零 sheet 保存
        wb.create_sheet(title="空表")
    try:
        wb.save(out_path)
    except OSError as e:
        if isinstance(e, PermissionError) or e.errno in (13, 33):
            raise TableToolError(busy_msg(out_path, "写入")) from e
        raise


def txt_to_xlsx(src, dst):
    """单个 txt → 单个 xlsx，返回表格数量。"""
    tables = parse_txt(src)
    dst = Path(dst)
    dst.parent.mkdir(parents=True, exist_ok=True)
    write_xlsx(tables, dst)
    return len(tables)


def main():
    ap = argparse.ArgumentParser(description="读表器：txt 表格 → Excel 展示")
    ap.add_argument("inputs", nargs="+", help="txt 表格文件或目录")
    ap.add_argument("-o", "--out", help="输出 xlsx 文件或目录（默认取 config.ini 中 excel_tables）")
    args = ap.parse_args()

    try:
        files = collect_inputs(args.inputs, ".txt")
        out = args.out or str(load_paths()["excel"])
        if args.out and Path(args.out).suffix == ".xlsx" and len(files) > 1:
            raise SystemExit("[错误] 多个输入文件时，-o 必须是目录")
        for root, src in files:
            tables = parse_txt(src)
            if not tables:
                print(f"[警告] {src} 没有任何 [表格]，跳过")
                continue
            dst = resolve_output(out, root, src, ".xlsx")
            dst.parent.mkdir(parents=True, exist_ok=True)
            write_xlsx(tables, dst)
            print(f"[读表器] {src} -> {dst}（{len(tables)} 个表格）")
    except TableToolError as e:
        raise SystemExit(f"[错误] {e}")


if __name__ == "__main__":
    main()
