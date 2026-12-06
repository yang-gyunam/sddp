/**
 * Doc page styles and bundled fonts. Pages are built as plain DOM (pagination measures them), so
 * their styles are injected once as a global stylesheet instead of component-scoped CSS.
 *
 * Tables keep proportional digits: Pretendard's tabular-figure glyphs carry no Unicode mapping
 * in the printed PDF, so numbers could not be copied or searched.
 *
 * Page box: 210 × 297 mm = 12 mm margin + 10 mm header + 253 mm body + 10 mm footer + 12 mm margin.
 */

export const DOC_STYLE_ID = 'sddp-doc-styles';
export const DOC_PRINT_ROOT_ID = 'sddp-doc-print';

interface DocFontFace {
  family: string;
  weight: string;
  url: string;
  format: string;
}

export const DOC_FONT_FACES: readonly DocFontFace[] = [
  {
    family: 'Pretendard',
    weight: '45 920',
    url: '/fonts/pretendard/1.3.9/PretendardVariable.woff2',
    format: 'woff2',
  },
  {
    family: 'D2Coding',
    weight: '400',
    url: '/fonts/d2coding/1.4.0/D2Coding-Regular.ttf',
    format: 'truetype',
  },
  {
    family: 'D2Coding',
    weight: '700',
    url: '/fonts/d2coding/1.4.0/D2Coding-Bold.ttf',
    format: 'truetype',
  },
  {
    family: 'Intel One Mono',
    weight: '400',
    url: '/fonts/intel-one-mono/1.5.0/IntelOneMono-Regular.woff2',
    format: 'woff2',
  },
  {
    family: 'Intel One Mono',
    weight: '700',
    url: '/fonts/intel-one-mono/1.5.0/IntelOneMono-Bold.woff2',
    format: 'woff2',
  },
];

const BODY_FONT = "'Pretendard', sans-serif";
const CODE_FONT = "'Intel One Mono', 'D2Coding', monospace";

function fontFaces(): string {
  return DOC_FONT_FACES.map(
    (face) =>
      `@font-face{font-family:'${face.family}';font-weight:${face.weight};font-style:normal;` +
      `font-display:block;src:url('${face.url}') format('${face.format}');}`
  ).join('\n');
}

export const DOC_CSS = `
${fontFaces()}
.doc-page{width:210mm;height:297mm;box-sizing:border-box;padding:12mm 20mm;display:flex;flex-direction:column;
  background:#fff;color:#1b1b1f;overflow:hidden;font-family:${BODY_FONT};-webkit-print-color-adjust:exact;print-color-adjust:exact}
.doc-page-header,.doc-page-footer{height:10mm;flex:none;display:flex;justify-content:space-between;gap:6mm;
  font-size:8pt;line-height:1.3;color:#5f6170;white-space:nowrap;overflow:hidden}
.doc-page-header{align-items:flex-start;border-bottom:0.25mm solid #d9dbe3}
.doc-page-footer{align-items:flex-end;border-top:0.25mm solid #d9dbe3}
.doc-page-header span,.doc-page-footer span{overflow:hidden;text-overflow:ellipsis}
.doc-page-body{height:253mm;flex:none;box-sizing:border-box;padding-top:5mm;overflow:hidden;display:flow-root}
.doc-flow{font-family:${BODY_FONT};font-size:10pt;line-height:1.6;word-break:keep-all;overflow-wrap:anywhere}
.doc-flow p,.doc-flow ul,.doc-flow ol,.doc-flow blockquote,.doc-flow pre,.doc-flow table,.doc-flow dl{margin:0 0 2.5mm}
.doc-flow ul{list-style-type:disc;padding-left:6mm}
.doc-flow ol{list-style-type:decimal;padding-left:9mm}
/* Keep list markers extractable as text in Chromium PDFs. */
.doc-flow li::marker{font-family:${CODE_FONT}}
.doc-flow ol>li::marker{content:counter(list-item) '. '}.doc-flow ul>li::marker{content:'• '}
.doc-flow li{margin:0 0 0.8mm}
.doc-flow blockquote{border-left:0.8mm solid #d9dbe3;padding-left:3mm;color:#41434f}
.doc-flow code,.doc-flow pre{font-family:${CODE_FONT}}
.doc-flow code{font-size:9pt;background:#f3f4f7;border-radius:0.6mm;padding:0 0.6mm}
.doc-flow pre{font-size:8.5pt;line-height:1.5;background:#f3f4f7;padding:2mm 3mm;white-space:pre-wrap;overflow-wrap:anywhere}
.doc-flow pre code{background:none;padding:0;font-size:inherit}
.doc-flow table{width:100%;border-collapse:collapse;font-size:9pt;line-height:1.45}
.doc-flow th,.doc-flow td{border:0.25mm solid #d9dbe3;padding:1.2mm 2mm;text-align:left;vertical-align:top}
.doc-flow thead th{background:#f3f4f7;font-weight:600}
.doc-flow h1,.doc-flow h2,.doc-flow h3,.doc-flow h4,.doc-flow h5,.doc-flow h6{line-height:1.3;margin:0 0 2mm;font-weight:700}
.doc-flow .doc-section{font-size:14pt;margin-top:7mm;padding-bottom:1.5mm;border-bottom:0.4mm solid #1b1b1f}
.doc-flow .doc-field{font-size:11pt;font-weight:600;margin-top:4mm;color:#2a2c36}
.doc-flow .doc-md h1{font-size:12pt}.doc-flow .doc-md h2{font-size:11pt}
.doc-flow .doc-md h3,.doc-flow .doc-md h4,.doc-flow .doc-md h5,.doc-flow .doc-md h6{font-size:10pt}
.doc-flow .doc-empty{color:#8a8c99}
.doc-flow .doc-clipped{max-height:248mm;overflow:hidden}
.doc-flow .doc-figure{margin:0 0 3mm;color:#1b1b1f;--color-bg-primary:#fff;--color-bg-secondary:#f3f4f7;
  --color-accent-primary:#3b5bdb;--color-text-primary:#1b1b1f;--color-text-secondary:#41434f;--color-text-tertiary:#5f6170}
.doc-flow .doc-figure svg{display:block;width:100%;height:auto;max-height:235mm}
.doc-cover{margin:6mm 0 4mm}
.doc-cover .doc-kind{font-size:9pt;letter-spacing:0.12em;text-transform:uppercase;color:#5f6170;margin:0 0 3mm}
.doc-cover h1{font-size:22pt;line-height:1.25;margin:0 0 6mm;font-weight:700}
.doc-cover dl{display:grid;grid-template-columns:32mm 1fr;gap:1.2mm 4mm;font-size:9.5pt;margin:0}
.doc-cover dt{color:#5f6170}.doc-cover dd{margin:0}
#${DOC_PRINT_ROOT_ID}{display:none}
@page sddp-doc{size:A4;margin:0}
@media print{
  html:has(> body > #${DOC_PRINT_ROOT_ID}),body:has(> #${DOC_PRINT_ROOT_ID}){height:auto !important;overflow:visible !important;background:#fff !important}
  body:has(> #${DOC_PRINT_ROOT_ID}) > *:not(#${DOC_PRINT_ROOT_ID}){display:none !important}
  #${DOC_PRINT_ROOT_ID}{display:block !important}
  #${DOC_PRINT_ROOT_ID} .doc-page{page:sddp-doc;break-after:page;margin:0;box-shadow:none}
  #${DOC_PRINT_ROOT_ID} .doc-page:last-child{break-after:auto}
}
`;

/** Inject the Doc stylesheet once per document. */
export function ensureDocStyles(doc: Document = document): void {
  if (doc.getElementById(DOC_STYLE_ID)) return;
  const style = doc.createElement('style');
  style.id = DOC_STYLE_ID;
  style.textContent = DOC_CSS;
  doc.head.appendChild(style);
}

/** Every family and weight Doc pages use, with text that exercises the glyphs the face must carry. */
export const DOC_FONT_CHECKS: readonly string[] = [
  "400 10pt 'Pretendard'",
  "600 10pt 'Pretendard'",
  "700 10pt 'Pretendard'",
  "400 10pt 'D2Coding'",
  "700 10pt 'D2Coding'",
  "400 10pt 'Intel One Mono'",
  "700 10pt 'Intel One Mono'",
];

/**
 * Load every Doc font before measuring. A page split with a fallback font would print
 * differently, so any face that fails to load is an error.
 */
export async function loadDocFonts(fonts: FontFaceSet = document.fonts): Promise<void> {
  const failed: string[] = [];
  for (const check of DOC_FONT_CHECKS) {
    const sample = check.includes('Intel') ? 'Aa0' : '가Aa0';
    try {
      const faces = await fonts.load(check, sample);
      if (faces.length === 0 || faces.some((face) => face.status !== 'loaded')) failed.push(check);
    } catch {
      failed.push(check);
    }
  }
  if (failed.length > 0) {
    throw new Error(`Document fonts could not be loaded: ${failed.join(', ')}.`);
  }
}
