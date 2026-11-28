# -*- coding: utf-8 -*-
"""配表器：读取 Excel 内容，转换为 txt 表格（读表器的逆向）。

GUI「保存修改」用它把内存中编辑过的 excel 数据写回 txt。

用法：
    python writer.py <xlsx文件或目录> [-o 输出txt路径或目录]

规则：与读表器相反——
- 每个 sheet 转成一个 [表格名] 段落（sheet 名即表格名）；
- 每列转成一个字段行：前 4 个单元格依次为字段变量名、字段名（中文）、
  字段描述、字段类型，其后为字段内容；
- 单元格之间用制表符分隔，空单元格即为空数据。

输出目录默认取 config.ini 的 txt_tables；文件被占用时抛 TableToolError
（命令行打印错误，前端弹窗警告）。
"""

import argparse
from pathlib import Path

from openpyxl import load_workbook

from settings import load_paths
from tablefmt import (
    Field, Table, TableToolError, busy_msg, collect_inputs, dump_txt,
    resolve_output, write_text_guard,
)


def _cell_str(value):
    """单元格值统一转为字符串（保持"文本"语义，1.0 → 1）。"""
    if value is None:
        return ""
    if isinstance(value, bool):
        return "TRUE" if value else "FALSE"
    if isinstance(value, float) and value.is_integer():
        return str(int(value))
    return str(value)


def xlsx_to_tables(path):
    """读取 xlsx，每个 sheet 还原成一张 Table。"""
    try:
        wb = load_workbook(path, data_only=True)
    except OSError as e:
        if isinstance(e, PermissionError) or e.errno in (13, 33):
            raise TableToolError(busy_msg(path, "读取")) from e
        raise
    tables = []
    for ws in wb.worksheets:
        fields = []
        for col in range(1, (ws.max_column or 0) + 1):
            cells = []
            for row in range(1, (ws.max_row or 0) + 1):
                cells.append(_cell_str(ws.cell(row=row, column=col).value))
            while cells and cells[-1] == "":
                cells.pop()  # 去掉列尾的空单元格
            if not cells:
                continue  # 整列为空
            if not cells[0]:
                print(f"[警告] {path}/{ws.title} 第{col}列缺少字段变量名，已跳过")
                continue
            f = Field(
                name=cells[0],
                zh_name=cells[1] if len(cells) > 1 else "",
                desc=cells[2] if len(cells) > 2 else "",
                type=cells[3] if len(cells) > 3 else "",
            )
            f.contents = cells[4:]
            fields.append(f)
        if fields:
            tables.append(Table(name=ws.title, fields=fields))
        else:
            print(f"[警告] {path}/{ws.title} 是空表，已跳过")
    return tables


def xlsx_to_txt(src, dst):
    """单个 xlsx → 单个 txt（替换原文件），返回表格数量（空表返回 0）。"""
    tables = xlsx_to_tables(src)
    dst = Path(dst)
    dst.parent.mkdir(parents=True, exist_ok=True)
    if not tables:
        return 0
    write_text_guard(dst, dump_txt(tables))
    return len(tables)


def main():
    ap = argparse.ArgumentParser(description="配表器：Excel → txt 表格（读表器的逆向）")
    ap.add_argument("inputs", nargs="+", help="xlsx 文件或目录")
    ap.add_argument("-o", "--out", help="输出 txt 文件或目录（默认取 config.ini 中 txt_tables）")
    args = ap.parse_args()

    try:
        files = collect_inputs(args.inputs, ".xlsx")
        out = args.out or str(load_paths()["txt"])
        if args.out and Path(args.out).suffix == ".txt" and len(files) > 1:
            raise SystemExit("[错误] 多个输入文件时，-o 必须是目录")
        for root, src in files:
            tables = xlsx_to_tables(src)
            if not tables:
                print(f"[警告] {src} 没有可转换的表格，跳过")
                continue
            dst = resolve_output(out, root, src, ".txt")
            dst.parent.mkdir(parents=True, exist_ok=True)
            write_text_guard(dst, dump_txt(tables))
            print(f"[配表器] {src} -> {dst}（{len(tables)} 个表格）")
    except TableToolError as e:
        raise SystemExit(f"[错误] {e}")


if __name__ == "__main__":
    main()
