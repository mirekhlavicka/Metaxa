// The formula editor of Metaxa.Web: CodeMirror 6 with a small language for the inequalities (x, y, z, functions, and /
// or / not, comparisons, sdf(name)), brackets coloured by depth, the matching bracket at the cursor, closing brackets.
// Bundled by esbuild (npm run build) into Metaxa.Web/wwwroot/lib/codemirror/formula-editor.js, which is committed, so
// building the app needs no npm. Used only through Metaxa.Web/Components/FormulaEditor.razor.
import { EditorState } from "@codemirror/state";
import { EditorView, keymap, drawSelection, highlightSpecialChars, placeholder } from "@codemirror/view";
import { defaultKeymap, history, historyKeymap } from "@codemirror/commands";
import { StreamLanguage, HighlightStyle, syntaxHighlighting, bracketMatching } from "@codemirror/language";
import { closeBrackets, closeBracketsKeymap } from "@codemirror/autocomplete";
import { Tag } from "@lezer/highlight";

// the functions of Metaxa.Meshing's ExpressionCompiler (its class comment), case-insensitive
const FUNCTIONS = new Set(("abs sign sqrt cbrt exp ln log log10 pow sin cos tan asin acos atan atan2 sinh cosh tanh " +
    "floor ceiling round truncate min max ieeeremainder if sdf").split(" "));
const VARIABLES = new Set(["x", "y", "z"]);
const CONSTANTS = new Set(["pi", "e"]);
const KEYWORDS = new Set(["and", "or", "not", "true", "false"]);
const DEPTHS = 4;     // bracket colours, repeating

const t = {
    number: Tag.define(), variable: Tag.define(), constant: Tag.define(), func: Tag.define(), unknown: Tag.define(),
    keyword: Tag.define(), compare: Tag.define(), operator: Tag.define(), string: Tag.define(), invalid: Tag.define(),
    bracket: Array.from({ length: DEPTHS }, () => Tag.define()),
};

const tokenTable = {
    number: t.number, variable: t.variable, constant: t.constant, func: t.func, unknown: t.unknown, keyword: t.keyword,
    compare: t.compare, operator: t.operator, string: t.string, invalid: t.invalid,
};
t.bracket.forEach((tag, i) => tokenTable["bracket" + i] = tag);

const formulaLanguage = StreamLanguage.define({
    name: "metaxa-formula",
    startState: () => ({ depth: 0 }),
    copyState: s => ({ depth: s.depth }),
    token(stream, state) {
        if (stream.eatSpace()) return null;
        if (stream.match(/^(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?/)) return "number";
        const word = stream.match(/^[A-Za-z_][A-Za-z0-9_]*/);
        if (word) {
            const w = word[0].toLowerCase();
            if (KEYWORDS.has(w)) return "keyword";
            if (VARIABLES.has(w)) return "variable";
            if (CONSTANTS.has(w)) return "constant";
            if (FUNCTIONS.has(w)) return "func";
            return "unknown";           // a mesh name in sdf(...), or a misspelt name
        }
        if (stream.match(/^'[^']*'?/) || stream.match(/^"[^"]*"?/)) return "string";
        const c = stream.next();
        if (c === "(") return "bracket" + (state.depth++ % DEPTHS);
        if (c === ")") { state.depth = Math.max(0, state.depth - 1); return "bracket" + (state.depth % DEPTHS); }
        if (c === "<" || c === ">") { stream.eat("="); return "compare"; }
        if ((c === "=" || c === "!") && stream.eat("=")) return "compare";
        if (c === "!" || (c === "&" && stream.eat("&")) || (c === "|" && stream.eat("|"))) return "keyword";
        if ("+-*/%?:,".includes(c)) { if (c === "*") stream.eat("*"); return "operator"; }
        return "invalid";               // ^ (not a power here), stray characters
    },
    tokenTable,
    languageData: { closeBrackets: { brackets: ["(", "'", "\""] } },
});

const highlight = HighlightStyle.define([
    { tag: t.number, color: "#e3b341" },
    { tag: t.variable, color: "#79c0ff" },
    { tag: t.constant, color: "#d2a8ff" },
    { tag: t.func, color: "#7ee787" },
    { tag: t.unknown, color: "#ffa198" },
    { tag: t.keyword, color: "#ff7b72", fontWeight: "600" },
    { tag: t.compare, color: "#ff7b72" },
    { tag: t.operator, color: "#c9d6e3" },
    { tag: t.string, color: "#a5d6ff" },
    { tag: t.invalid, color: "#f85149", textDecoration: "underline wavy" },
    ...["#ffd33d", "#f778ba", "#58a6ff", "#56d364"].map((color, i) => ({ tag: t.bracket[i], color })),
]);

const theme = EditorView.theme({
    "&": { color: "var(--text)", backgroundColor: "var(--bg)", fontSize: "14px" },
    ".cm-content": { fontFamily: "Consolas, 'Cascadia Mono', monospace", lineHeight: "1.45", padding: "8px 0", caretColor: "var(--text)" },
    ".cm-line": { padding: "0 10px" },
    "&.cm-focused": { outline: "none" },
    "&.cm-focused .cm-cursor": { borderLeftColor: "var(--text)" },
    ".cm-selectionBackground, &.cm-focused .cm-selectionBackground, ::selection": { backgroundColor: "#2f81f766 !important" },
    ".cm-matchingBracket, &.cm-focused .cm-matchingBracket": { backgroundColor: "#ffffff26", outline: "1px solid #ffffff66", borderRadius: "2px" },
    ".cm-nonmatchingBracket, &.cm-focused .cm-nonmatchingBracket": { backgroundColor: "#f8514955", color: "#fff" },
    ".cm-placeholder": { color: "var(--faint)" },
}, { dark: true });

/**
 * Creates an editor in `parent` with `text`. Every change of the text is sent to .NET (`dotNetRef.OnChanged(text)`), and
 * Escape too (`dotNetRef.OnEscape()`).
 * options: { ariaLabel, placeholder }. Returns an object with setValue(text) (no event; nothing if unchanged) and destroy().
 */
export function create(parent, text, dotNetRef, options = {}) {
    let applying = false;
    const view = new EditorView({
        parent,
        state: EditorState.create({
            doc: text ?? "",
            extensions: [
                history(),
                drawSelection(),
                highlightSpecialChars(),
                bracketMatching(),
                closeBrackets(),
                // Escape is reported (the large editor closes) and not consumed
                keymap.of([{ key: "Escape", run: () => { dotNetRef.invokeMethodAsync("OnEscape"); return false; } }]),
                keymap.of([...closeBracketsKeymap, ...defaultKeymap, ...historyKeymap]),
                formulaLanguage,
                syntaxHighlighting(highlight),
                theme,
                EditorView.lineWrapping,
                options.placeholder ? placeholder(options.placeholder) : [],
                EditorView.contentAttributes.of({
                    "aria-label": options.ariaLabel ?? "Formula", spellcheck: "false", autocapitalize: "off", autocorrect: "off",
                }),
                EditorView.updateListener.of(u => {
                    if (u.docChanged && !applying) dotNetRef.invokeMethodAsync("OnChanged", u.state.doc.toString());
                }),
            ],
        }),
    });
    return {
        setValue(value) {
            value ??= "";
            if (view.state.doc.toString() === value) return;
            applying = true;
            try { view.dispatch({ changes: { from: 0, to: view.state.doc.length, insert: value } }); }
            finally { applying = false; }
        },
        focus() { view.focus(); },
        destroy() { view.destroy(); },
    };
}
