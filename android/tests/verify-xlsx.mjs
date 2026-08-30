import fs from "node:fs/promises";
import { FileBlob, SpreadsheetFile } from "@oai/artifact-tool";

const inputPath = process.argv[2];
const outputDir = process.argv[3];
if (!inputPath || !outputDir) throw new Error("input xlsx and output directory are required");

await fs.mkdir(outputDir, { recursive: true });
const input = await FileBlob.load(inputPath);
const workbook = await SpreadsheetFile.importXlsx(input);

const sheets = await workbook.inspect({ kind: "sheet", include: "id,name", maxChars: 3000 });
console.log(sheets.ndjson);
for (const sheetName of ["每题统计", "学生统计", "错误率排序", "识别异常"]) {
  const table = await workbook.inspect({
    kind: "table",
    range: `${sheetName}!A1:G12`,
    include: "values,formulas",
    tableMaxRows: 12,
    tableMaxCols: 7,
    maxChars: 4000,
  });
  console.log(table.ndjson);
  const preview = await workbook.render({ sheetName, autoCrop: "all", scale: 1.5, format: "png" });
  const safeName = {"每题统计":"questions", "学生统计":"students", "错误率排序":"top10", "识别异常":"anomalies"}[sheetName];
  await fs.writeFile(`${outputDir}/${safeName}.png`, new Uint8Array(await preview.arrayBuffer()));
}

const errors = await workbook.inspect({
  kind: "match",
  searchTerm: "#REF!|#DIV/0!|#VALUE!|#NAME\\?|#N/A",
  options: { useRegex: true, maxResults: 100 },
  summary: "formula error scan",
});
console.log(errors.ndjson);
