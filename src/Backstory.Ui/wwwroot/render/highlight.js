// A small syntax highlighter, written rather than vendored.
//
// Research R5 planned to vendor highlight.js, on the reasoning that C# is genuinely
// awkward to tokenise — verbatim strings, interpolated strings, raw string literals and
// generics all defeat the obvious approach — and that the highlighter carries much of
// the visual quality of the product.
//
// It is written here instead, and the reason is this repository's own standard rather
// than a change of mind about the difficulty. A 35 KB minified blob fetched from a CDN
// cannot be reviewed, and this is a codebase where the ban lists, the subprocess
// allowlist and the untrusted-content boundary all exist so that a reader can answer
// "what can this program do?" by reading it. An unreadable dependency in the one file
// that renders untrusted source would be the weakest link in that chain by a distance.
//
// The trade is real and worth stating: this handles the constructs below and will
// under-colour something exotic. It cannot mis-execute anything, because it emits text
// nodes and spans and never markup — see render/text.js.

const KEYWORDS = new Set([
  "abstract", "as", "async", "await", "base", "bool", "break", "byte", "case", "catch",
  "char", "checked", "class", "const", "continue", "decimal", "default", "delegate",
  "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally",
  "fixed", "float", "for", "foreach", "get", "goto", "if", "implicit", "in", "init",
  "int", "interface", "internal", "is", "lock", "long", "namespace", "new", "null",
  "object", "operator", "out", "override", "params", "private", "protected", "public",
  "readonly", "record", "ref", "return", "sbyte", "sealed", "set", "short", "sizeof",
  "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try",
  "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "var", "virtual",
  "void", "volatile", "when", "where", "while", "with", "yield",
  // The fallback languages the corpus covers. Sharing one set over-colours a little —
  // "def" in a C# file is not a keyword — and that is a far smaller error than
  // colouring nothing at all in six languages.
  "def", "elif", "except", "from", "func", "import", "lambda", "let", "package", "pass",
  "raise", "self", "type",
]);

const TOKEN = /(\/\/[^\n]*|#[^\n]*)|(\/\*[\s\S]*?\*\/)|("""[\s\S]*?"""|@"(?:[^"]|"")*"|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*')|(\b\d[\d_]*(?:\.\d+)?(?:[eE][+-]?\d+)?[fFdDmMuUlL]*\b)|([A-Za-z_][A-Za-z0-9_]*)/g;

/**
 * Splits one line into spans. Returns a document fragment, never a string.
 *
 * Line by line rather than whole-file, because a source window is at most a couple of
 * dozen lines and each is rendered in its own row. The cost is that a block comment or
 * a raw string spanning lines is coloured only on the lines where its delimiters sit —
 * visible, minor, and not worth carrying parser state across rows to fix.
 */
export function highlightLine(line) {
  const fragment = document.createDocumentFragment();
  let last = 0;

  for (const match of String(line).matchAll(TOKEN)) {
    if (match.index > last) {
      fragment.appendChild(document.createTextNode(line.slice(last, match.index)));
    }

    const [text, comment, block, str, number, word] = match;
    let kind = null;

    if (comment || block) kind = "tok-comment";
    else if (str) kind = "tok-string";
    else if (number) kind = "tok-number";
    else if (word && KEYWORDS.has(word)) kind = "tok-keyword";

    if (kind) {
      const span = document.createElement("span");
      span.className = kind;
      span.textContent = text;
      fragment.appendChild(span);
    } else {
      fragment.appendChild(document.createTextNode(text));
    }

    last = match.index + text.length;
  }

  if (last < line.length) {
    fragment.appendChild(document.createTextNode(line.slice(last)));
  }

  return fragment;
}
