// Builds docs/LenSync_User_Manual.docx from docs/USER_MANUAL.md (the Markdown file is the source; rebuild
// after editing it). Usage, from the repo root:
//   node tools\manual\build_docx.js
//   powershell -ExecutionPolicy Bypass -File tools\manual\finish.ps1   (fills the table of contents in Word, makes the PDF)
// Needs the `docx` npm package. Colours are the app's theme (Helpers/UiTheme.vb).

const fs = require("fs");
const path = require("path");
const {
  Document, Packer, Paragraph, TextRun, ImageRun, Table, TableRow, TableCell, Header, Footer,
  AlignmentType, HeadingLevel, BorderStyle, WidthType, ShadingType, LevelFormat, PageNumber,
  TableOfContents, PageBreak, TabStopType, VerticalAlign, TableLayoutType,
} = require("docx");

const ROOT = path.resolve(__dirname, "..", "..");
const SRC = path.join(ROOT, "docs", "USER_MANUAL.md");
const OUT = path.join(ROOT, "docs", "LenSync_User_Manual.docx");
const DOCS = path.join(ROOT, "docs");
const LOGO = path.join(ROOT, "LenSyncAccounting", "Resources", "lensync-logo.png");
const VERSION = "0.1.0";
const EDITION = "December 2026";

// Theme (UiTheme.vb)
const NAVY = "0B1F3A", BLUE = "3B5B8C", GOLD = "C9A227", DARK_GOLD = "8A6A12", LIGHT_GOLD = "FBF3DC";
const TEXT = "1B2A41", MUTED = "5B6B82", CARD_BORDER = "E3E8F0", PAGE_BG = "F2F4F8", WHITE = "FFFFFF";
const FONT = "Segoe UI", MONO = "Consolas";

// US Letter, 1" margins: 6.5" of text width.
const PAGE_W = 12240, PAGE_H = 15840, MARGIN = 1440, TEXT_W = PAGE_W - 2 * MARGIN;
const TEXT_PX = 624; // 6.5" at 96 dpi

// ---------------------------------------------------------------- inline text

/** **bold**, *italic*, `code`, [text](link) -> TextRuns. */
function runs(text, base = {}) {
  const out = [];
  const re = /(\*\*[^*]+\*\*|\*[^*\s][^*]*\*|`[^`]+`|\[[^\]]+\]\([^)]+\))/g;
  let last = 0, m;
  const push = (t, extra = {}) => { if (t) out.push(new TextRun({ text: t, font: FONT, color: TEXT, ...base, ...extra })); };
  while ((m = re.exec(text)) !== null) {
    push(text.slice(last, m.index));
    const tok = m[0];
    if (tok.startsWith("**")) {
      // bold may hold italic inside (rare): strip the markers
      push(tok.slice(2, -2).replace(/\*/g, ""), { bold: true });
    } else if (tok.startsWith("*")) {
      push(tok.slice(1, -1), { italics: true });
    } else if (tok.startsWith("`")) {
      push(tok.slice(1, -1), { font: MONO, color: DARK_GOLD, size: (base.size || 21) - 2,
        shading: { type: ShadingType.CLEAR, color: "auto", fill: PAGE_BG } });
    } else {
      push(tok.replace(/^\[([^\]]+)\].*$/, "$1"));
    }
    last = m.index + tok.length;
  }
  push(text.slice(last));
  return out;
}

// ---------------------------------------------------------------- images

function imageSize(file) {
  const b = fs.readFileSync(file);
  return { w: b.readUInt32BE(16), h: b.readUInt32BE(20), data: b };
}

let figure = 0;
function figureBlocks(alt, rel, maxPx = TEXT_PX) {
  const file = path.join(DOCS, rel);
  const img = imageSize(file);
  // Dialog screenshots (narrow) stay smaller than full-screen ones.
  const width = Math.min(maxPx, img.w < 1000 ? Math.round(maxPx * 0.72) : maxPx);
  const height = Math.round(img.h * width / img.w);
  figure++;
  return [
    new Paragraph({
      alignment: AlignmentType.CENTER, keepNext: true, spacing: { before: 160, after: 60 },
      children: [new ImageRun({ type: "png", data: img.data, transformation: { width, height },
        altText: { title: alt, description: alt, name: path.basename(rel) },
        outline: { type: "solidFill", solidFillType: "rgb", value: CARD_BORDER } })],
    }),
    new Paragraph({
      alignment: AlignmentType.CENTER, spacing: { after: 220 },
      children: [new TextRun({ text: `Figure ${figure}. `, font: FONT, size: 17, bold: true, color: MUTED }),
                 new TextRun({ text: alt, font: FONT, size: 17, italics: true, color: MUTED })],
    }),
  ];
}

// ---------------------------------------------------------------- tables

const cellBorder = { style: BorderStyle.SINGLE, size: 4, color: CARD_BORDER };
const borders = { top: cellBorder, bottom: cellBorder, left: cellBorder, right: cellBorder,
                  insideHorizontal: cellBorder, insideVertical: cellBorder };

function splitRow(line) {
  return line.trim().replace(/^\|/, "").replace(/\|$/, "").split("|").map(s => s.trim());
}

function tableBlock(lines, indentDxa = 0) {
  const header = splitRow(lines[0]);
  const aligns = splitRow(lines[1]).map(s => s.startsWith(":") && s.endsWith(":") ? AlignmentType.CENTER : AlignmentType.LEFT);
  const body = lines.slice(2).map(splitRow);
  const width = TEXT_W - indentDxa;

  // Column widths from content length (tick columns stay narrow).
  const n = header.length;
  const weight = header.map((h, i) => {
    const lens = [h, ...body.map(r => r[i] || "")].map(s => s.replace(/[*`]/g, "").replace(/!\[[^\]]*\]\([^)]*\)/, "x".repeat(30)).length);
    const avg = lens.reduce((a, b) => a + b, 0) / lens.length;
    return Math.max(11, Math.min(60, Math.max(avg, h.length)));
  });
  const total = weight.reduce((a, b) => a + b, 0);
  const cols = weight.map(w => Math.floor(width * w / total));
  cols[n - 1] += width - cols.reduce((a, b) => a + b, 0);

  // A short table stays on one page.
  const cell = (text, i, isHead, shaded, keepNext) => {
    let children;
    const img = /^!\[([^\]]*)\]\(([^)]+)\)$/.exec(text);
    if (img) {
      const data = imageSize(path.join(DOCS, img[2]));
      const w = Math.round(cols[i] / 1440 * 96) - 16;
      children = [new Paragraph({ children: [new ImageRun({ type: "png", data: data.data,
        transformation: { width: w, height: Math.round(data.h * w / data.w) },
        altText: { title: img[1], description: img[1], name: path.basename(img[2]) } })] })];
    } else {
      children = [new Paragraph({ keepNext, alignment: aligns[i], spacing: { before: 0, after: 0, line: 264 },
        children: runs(text, isHead ? { bold: true, color: WHITE, size: 19 } : { size: 19 }) })];
    }
    return new TableCell({
      width: { size: cols[i], type: WidthType.DXA },
      margins: { top: 90, bottom: 90, left: 120, right: 120 },
      verticalAlign: VerticalAlign.CENTER,
      shading: { type: ShadingType.CLEAR, color: "auto", fill: isHead ? NAVY : (shaded ? "F7F9FC" : WHITE) },
      children,
    });
  };

  return new Table({
    width: { size: width, type: WidthType.DXA },
    columnWidths: cols,
    layout: TableLayoutType.FIXED,
    indent: indentDxa ? { size: indentDxa, type: WidthType.DXA } : undefined,
    borders,
    rows: [
      new TableRow({ tableHeader: true, cantSplit: true, children: header.map((h, i) => cell(h, i, true, false, body.length <= 5)) }),
      ...body.map((r, k) => new TableRow({ cantSplit: true, children: header.map((_, i) => cell(r[i] || "", i, false, k % 2 === 1, body.length <= 5 && k < body.length - 1)) })),
    ],
  });
}

// ---------------------------------------------------------------- blocks

function callout(text) {
  const goldBar = { style: BorderStyle.SINGLE, size: 24, color: GOLD, space: 8 };
  return new Paragraph({
    spacing: { before: 160, after: 200, line: 288 },
    indent: { left: 200, right: 200 },
    border: { left: goldBar },
    shading: { type: ShadingType.CLEAR, color: "auto", fill: LIGHT_GOLD },
    children: [new TextRun({ text: "Important  ", bold: true, font: FONT, color: DARK_GOLD, size: 20 }), ...runs(text, { size: 20 })],
  });
}

function audience(text) {
  // "*Administrator and Staff.*" right under a section title.
  return new Paragraph({
    spacing: { before: 0, after: 200 },
    children: [new TextRun({ text: "WHO  ", bold: true, font: FONT, size: 16, color: DARK_GOLD, characterSpacing: 20 }),
               ...runs(text, { size: 19, color: MUTED })],
  });
}

function para(text) {
  return new Paragraph({ spacing: { after: 140, line: 288 }, children: runs(text) });
}

let listInstance = 0;
function listItem(text, kind, level, instance) {
  return new Paragraph({
    numbering: kind === "num" ? { reference: "steps", level: 0, instance } : { reference: "bullets", level },
    spacing: { after: 80, line: 276 },
    children: runs(text),
  });
}

// ---------------------------------------------------------------- Markdown -> blocks

function convert(md) {
  const lines = md.replace(/\r\n/g, "\n").split("\n");
  const blocks = [];
  let i = 0, skipContents = false, afterHeading = false;

  while (i < lines.length) {
    const line = lines[i];
    const t = line.trim();

    if (t.startsWith("# ")) { i++; continue; }                                   // title: on the cover
    if (t === "**Contents**") { skipContents = true; i++; continue; }            // replaced by the Word TOC
    if (t === "---") { skipContents = false; i++; continue; }
    if (skipContents || t === "") { i++; continue; }

    let m;
    if ((m = /^(#{2,4}) (.*)$/.exec(t))) {
      const level = m[1].length;
      const heading = level === 2 ? HeadingLevel.HEADING_1 : level === 3 ? HeadingLevel.HEADING_2 : HeadingLevel.HEADING_3;
      blocks.push(new Paragraph({ heading, pageBreakBefore: level === 2, children: [new TextRun(m[2])] }));
      afterHeading = true; i++; continue;
    }

    if ((m = /^!\[([^\]]*)\]\(([^)]+)\)$/.exec(t))) {
      blocks.push(...figureBlocks(m[1], m[2]));
      afterHeading = false; i++; continue;
    }

    if (t.startsWith(">")) {
      const parts = [];
      while (i < lines.length && lines[i].trim().startsWith(">")) { parts.push(lines[i].trim().replace(/^>\s?/, "")); i++; }
      blocks.push(callout(parts.join(" ")));
      afterHeading = false; continue;
    }

    if (t.startsWith("|")) {
      const indent = line.length - line.trimStart().length;
      const rows = [];
      while (i < lines.length && lines[i].trim().startsWith("|")) { rows.push(lines[i]); i++; }
      blocks.push(tableBlock(rows, indent ? 360 : 0));
      blocks.push(new Paragraph({ spacing: { after: 120 }, children: [] }));
      afterHeading = false; continue;
    }

    if (/^\d+\. /.test(t) || /^\s*- /.test(line)) {
      // A whole list, with continuation lines and any table nested in an item.
      const numbered = /^\d+\. /.test(t);
      const instance = ++listInstance;
      while (i < lines.length) {
        const l = lines[i];
        const lt = l.trim();
        const ind = l.length - l.trimStart().length;
        if (lt === "") {
          // a blank line ends the list unless the next line is still part of it (indented)
          const next = lines[i + 1] || "";
          if (next.startsWith("  ") && !next.trim().startsWith("|")) { i++; continue; }
          if (next.trim().startsWith("|") && next.startsWith("  ")) { i++; continue; }
          break;
        }
        if (lt.startsWith("|") && ind > 0) {
          const rows = [];
          while (i < lines.length && lines[i].trim().startsWith("|")) { rows.push(lines[i]); i++; }
          blocks.push(new Paragraph({ spacing: { after: 60 }, children: [] }));
          blocks.push(tableBlock(rows, 360));
          blocks.push(new Paragraph({ spacing: { after: 100 }, children: [] }));
          continue;
        }
        let mm;
        if ((mm = /^(\s*)(\d+\.|-) (.*)$/.exec(l))) {
          const kind = mm[2] === "-" ? "bullet" : "num";
          const level = kind === "bullet" ? Math.min(2, Math.floor(mm[1].length / 2)) : 0;
          let text = mm[3];
          i++;
          // continuation lines: indented, not a new item / table
          while (i < lines.length && lines[i].startsWith("  ") && !/^\s*(\d+\.|-) /.test(lines[i]) && !lines[i].trim().startsWith("|") && lines[i].trim() !== "") {
            text += " " + lines[i].trim(); i++;
          }
          blocks.push(listItem(text, kind, level, instance));
          continue;
        }
        if (ind === 0 && !/^\d+\. /.test(lt)) break;
        i++;
      }
      afterHeading = false; continue;
    }

    // paragraph: join until a blank line or another block
    const parts = [t]; i++;
    while (i < lines.length) {
      const n = lines[i].trim();
      if (n === "" || /^(#|!\[|>|\||---|\d+\. |- )/.test(n)) break;
      parts.push(n); i++;
    }
    const text = parts.join(" ");
    if (afterHeading && /^\*[^*]/.test(text)) {
      blocks.push(audience(text));
    } else if (/^\*\*[^*]+\*\*$/.test(text)) {
      // a bold line on its own ("Back up now"): a small run-in heading
      blocks.push(new Paragraph({ keepNext: true, spacing: { before: 160, after: 80 },
        children: [new TextRun({ text: text.slice(2, -2), bold: true, font: FONT, size: 21, color: NAVY })] }));
    } else {
      blocks.push(para(text));
    }
    afterHeading = false;
  }
  return blocks;
}

// ---------------------------------------------------------------- front matter

function goldRule(after = 200) {
  return new Paragraph({ spacing: { after }, border: { bottom: { style: BorderStyle.SINGLE, size: 12, color: GOLD, space: 1 } }, children: [] });
}

function coverShot() {
  const img = imageSize(path.join(DOCS, "manual", "images", "dashboard.png"));
  const width = TEXT_PX, height = Math.round(img.h * width / img.w);
  return new Paragraph({ children: [new ImageRun({ type: "png", data: img.data, transformation: { width, height },
    altText: { title: "The LenSync dashboard", description: "The LenSync dashboard", name: "cover-dashboard" },
    outline: { type: "solidFill", solidFillType: "rgb", value: CARD_BORDER } })] });
}

/** Conventions used in the manual (Word edition only), under "About this manual". */
function conventions() {
  const rows = [
    "| You see | It means |",
    "|---|---|",
    "| **Save changes** | A button, menu item or field name on the screen. |",
    "| **More > Record payment** | Open the **More** menu, then choose **Record payment**. |",
    "| Settings > General | A screen, then a section in it. |",
    "| `seed.sql`, `admin` | A file name, or text you type exactly as shown. |",
    "| WHO  *Administrator only.* | Who can use that part of LenSync. |",
  ];
  return [
    new Paragraph({ heading: HeadingLevel.HEADING_2, children: [new TextRun("How to read this manual")] }),
    para("Sections 1 and 2 are for setting LenSync up and logging in. Sections 3 to 10 follow the screens in the order of the sidebar. Section 11 lists the messages you may see and what to do; section 12 explains the accounting words used."),
    tableBlock(rows),
    new Paragraph({ spacing: { after: 120 }, children: [] }),
    callout("boxes like this one warn about steps that replace or remove data."),
    para("The pictures show LenSync with its example data (section 1.3), mostly on a 1366 × 768 screen. Your studio's name, logo and records appear in their place."),
  ];
}

function cover() {
  const logo = fs.readFileSync(LOGO);
  const line = (text, opts, spacing) => new Paragraph({ spacing, children: [new TextRun({ text, font: FONT, ...opts })] });
  return [
    new Paragraph({ spacing: { before: 600, after: 360 }, children: [new ImageRun({ type: "png", data: logo, transformation: { width: 120, height: 120 },
      altText: { title: "LenSync logo", description: "LenSync logo", name: "lensync-logo" } })] }),
    line("LenSync", { size: 80, bold: true, color: NAVY }, { after: 0 }),
    line("User Manual", { size: 48, color: DARK_GOLD }, { after: 240 }),
    goldRule(240),
    line("Accounting Management System for Photo Studios", { size: 28, color: TEXT }, { after: 120 }),
    line("For studio owners (Administrators) and staff", { size: 22, color: MUTED }, { after: 480 }),
    coverShot(),
    line(`Version ${VERSION}`, { size: 20, bold: true, color: NAVY }, { before: 480, after: 40 }),
    line(EDITION, { size: 20, color: MUTED }, { after: 0 }),
    new Paragraph({ children: [new PageBreak()] }),
  ];
}

function contents(introBlocks) {
  return [
    new Paragraph({ spacing: { after: 120 }, children: [new TextRun({ text: "Contents", font: FONT, size: 36, bold: true, color: NAVY })] }),
    goldRule(200),
    new TableOfContents("Contents", { hyperlink: true, headingStyleRange: "1-2" }),
    new Paragraph({ children: [new PageBreak()] }),
    new Paragraph({ heading: HeadingLevel.HEADING_1, children: [new TextRun("About this manual")] }),
    ...introBlocks,
    ...conventions(),
  ];
}

// ---------------------------------------------------------------- document

const md = fs.readFileSync(SRC, "utf8");
// The paragraphs before "**Contents**" are the introduction.
const introMd = md.split("**Contents**")[0].split("\n").filter(l => !l.startsWith("# ")).join("\n");
const intro = convert(introMd);
const body = convert("**Contents**\n" + md.split("**Contents**")[1]);

const heading = (size, color, before, after, extra = {}) => ({
  run: { font: FONT, size, bold: true, color },
  paragraph: { spacing: { before, after }, keepNext: true, keepLines: true, ...extra },
});

const doc = new Document({
  creator: "LenSync",
  title: "LenSync User Manual",
  description: "User manual for the LenSync accounting management system",
  features: { updateFields: true },
  styles: {
    default: { document: { run: { font: FONT, size: 21, color: TEXT } } },
    paragraphStyles: [
      { id: "Heading1", name: "Heading 1", basedOn: "Normal", next: "Normal", quickFormat: true,
        ...heading(36, NAVY, 0, 240, { outlineLevel: 0, border: { bottom: { style: BorderStyle.SINGLE, size: 12, color: GOLD, space: 6 } } }) },
      { id: "Heading2", name: "Heading 2", basedOn: "Normal", next: "Normal", quickFormat: true,
        ...heading(26, NAVY, 320, 120, { outlineLevel: 1 }) },
      { id: "Heading3", name: "Heading 3", basedOn: "Normal", next: "Normal", quickFormat: true,
        ...heading(22, BLUE, 240, 80, { outlineLevel: 2 }) },
    ],
  },
  numbering: {
    config: [
      { reference: "bullets", levels: [0, 1, 2].map(level => ({
          level, format: LevelFormat.BULLET, text: ["•", "–", "▪"][level], alignment: AlignmentType.LEFT,
          style: { run: { color: GOLD }, paragraph: { indent: { left: 360 + level * 360, hanging: 240 } } } })) },
      { reference: "steps", levels: [{ level: 0, format: LevelFormat.DECIMAL, text: "%1.", alignment: AlignmentType.LEFT,
          style: { run: { bold: true, color: NAVY }, paragraph: { indent: { left: 400, hanging: 300 } } } }] },
    ],
  },
  sections: [{
    properties: {
      titlePage: true,
      page: { size: { width: PAGE_W, height: PAGE_H }, margin: { top: MARGIN, bottom: MARGIN, left: MARGIN, right: MARGIN, header: 600, footer: 600 } },
    },
    headers: {
      first: new Header({ children: [new Paragraph({ children: [] })] }),
      default: new Header({ children: [new Paragraph({
        tabStops: [{ type: TabStopType.RIGHT, position: TEXT_W }],
        border: { bottom: { style: BorderStyle.SINGLE, size: 6, color: GOLD, space: 4 } },
        children: [new TextRun({ text: "LenSync", font: FONT, size: 17, bold: true, color: NAVY }),
                   new TextRun({ text: "  User Manual", font: FONT, size: 17, color: MUTED }),
                   new TextRun({ text: `\tVersion ${VERSION}`, font: FONT, size: 17, color: MUTED })] })] }),
    },
    footers: {
      first: new Footer({ children: [new Paragraph({ children: [] })] }),
      default: new Footer({ children: [new Paragraph({ alignment: AlignmentType.CENTER, children: [
        new TextRun({ children: ["Page ", PageNumber.CURRENT, " of ", PageNumber.TOTAL_PAGES], font: FONT, size: 17, color: MUTED })] })] }),
    },
    children: [...cover(), ...contents(intro), ...body],
  }],
});

Packer.toBuffer(doc).then(buf => {
  fs.writeFileSync(OUT, buf);
  console.log(`wrote ${OUT} (${figure} figures, ${(buf.length / 1024).toFixed(0)} KB)`);
});
