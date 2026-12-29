// A virtual TypeScript compiler host. Source and declarations arrive as strings.
function compileTypeScriptPackageJson(sources, entry, declarations, returnLastExpression) {
  return JSON.stringify(compileTypeScriptPackage(sources, entry, declarations, returnLastExpression));
}

function compileTypeScriptPackage(sources, entry, declarations, returnLastExpression) {
  const roots = ["/" + entry, ...Object.keys(declarations)];
  const files = new Map([...Object.entries(declarations), ...Object.entries(sources)]);
  const modules = Object.create(null);
  const options = compilerOptions();
  const read = name => files.get(name) ?? readTypeScriptLib(name.split("/").pop()) ?? undefined;
  const host = {
    getSourceFile(name, languageVersion) {
      const text = read(name);
      return text === undefined ? undefined : ts.createSourceFile(name, text, languageVersion, true);
    },
    getDefaultLibFileName: () => "/lib.es2020.d.ts",
    writeFile(name, text) {
      if (name.endsWith(".js")) modules[name.slice("/__emit".length)] = text;
    },
    getCurrentDirectory: () => "/",
    getDirectories: () => [],
    directoryExists: () => true,
    fileExists: name => read(name) !== undefined,
    readFile: read,
    getCanonicalFileName: name => name,
    useCaseSensitiveFileNames: () => true,
    getNewLine: () => "\n"
  };
  const program = ts.createProgram(roots, options, host);
  const diagnostics = ts.getPreEmitDiagnostics(program);
  if (diagnostics.length === 0) {
    // Interactive function bodies can return the last expression. Check the
    // original program first so all diagnostics keep their editor positions.
    const interactive = context => file => {
      const last = file.statements[file.statements.length - 1];
      if (!last || !ts.isExpressionStatement(last)) return file;
      if (program.getTypeChecker().getTypeAtLocation(last.expression).flags & ts.TypeFlags.Void) return file;
      const factory = context.factory;
      return factory.updateSourceFile(file, [
        ...file.statements.slice(0, -1), factory.createReturnStatement(last.expression)
      ]);
    };
    const result = program.emit(undefined, undefined, undefined, false,
      returnLastExpression ? { before: [interactive] } : undefined);
    if (!result.emitSkipped) return { modules };
    diagnostics.push(...result.diagnostics);
  }
  return {
    errors: diagnostics.map(item => {
      const location = item.file && item.start !== undefined
        ? item.file.getLineAndCharacterOfPosition(item.start)
        : null;
      return {
        code: item.code,
        message: ts.flattenDiagnosticMessageText(item.messageText, "\n"),
        file: item.file?.fileName.slice(1) ?? null,
        line: location ? location.line + 1 : null,
        column: location ? location.character + 1 : null
      };
    })
  };
}

function compilerOptions() {
  return {
    target: ts.ScriptTarget.ES2020,
    module: ts.ModuleKind.CommonJS,
    moduleResolution: ts.ModuleResolutionKind.Node10,
    allowJs: true,
    strict: true,
    skipLibCheck: true,
    lib: ["lib.es2020.d.ts"],
    outDir: "/__emit",
    rootDir: "/",
    noEmitOnError: true
  };
}

// QuickJS has no Intl. The compiler uses Collator for completion ordering.
// Give the compiler realm a deterministic ordinal ordering without changing the script realm.
if (typeof Intl === "undefined") {
  globalThis.Intl = { Collator: class {
    static supportedLocalesOf() { return []; }
    compare(left, right) { return left < right ? -1 : left > right ? 1 : 0; }
  }};
}

// Keep source snapshots on the compiler's owning thread. The workspace and ambient declarations
// have independent revisions so a caret move does not rebuild the type graph.
let editor;
function languageService() {
  const files = new Map();
  const options = compilerOptions();
  const read = name => files.get(name)?.text ?? readTypeScriptLib(name.split("/").pop()) ?? undefined;
  let version = 0;
  const service = ts.createLanguageService({
    getCompilationSettings: () => options,
    getScriptFileNames: () => [...files.keys()],
    getScriptVersion: name => String(files.get(name)?.version ?? 0),
    getProjectVersion: () => String(version),
    getScriptSnapshot(name) {
      const text = read(name);
      if (text !== undefined) return ts.ScriptSnapshot.fromString(text);
    },
    getDefaultLibFileName: () => "/lib.es2020.d.ts",
    getCurrentDirectory: () => "/",
    getDirectories: () => [],
    directoryExists: () => true,
    fileExists: name => read(name) !== undefined,
    readFile: read,
    useCaseSensitiveFileNames: () => true,
    getNewLine: () => "\n"
  });
  return (name, source, declarations) => {
    const next = new Map(Object.entries(declarations));
    next.set(name, source);
    for (const key of files.keys()) if (!next.has(key)) { files.delete(key); version++; }
    for (const [key, text] of next) {
      if (files.get(key)?.text !== text) files.set(key, { text, version: ++version });
    }
    return service;
  };
}

function inspectTypeScript(name, source, caret, complete, declarations) {
  editor ??= languageService();
  const service = editor(name, source, declarations);
  const display = ts.displayPartsToString;
  const range = { start: 0, length: source.length };
  // The 2020 semantic format packs the one-based token kind above the modifier byte.
  const semantic = service.getEncodedSemanticClassifications(name, range, ts.SemanticClassificationFormat.TwentyTwenty);
  const kinds = ["class", "enum", "interface", "namespace", "typeParameter", "type", "parameter",
    "variable", "enumMember", "property", "function", "member"];
  const symbols = new Map();
  for (let i = 0; i < semantic.spans.length; i += 3)
    symbols.set(semantic.spans[i], kinds[(semantic.spans[i + 2] >> 8) - 1]);
  const colors = [];
  for (const { textSpan, classificationType } of service.getSyntacticClassifications(name, range)) {
    if (classificationType === "punctuation" || classificationType === "operator") continue;
    colors.push([textSpan.start, textSpan.length, symbols.get(textSpan.start) ?? classificationType]);
  }
  const diagnostics = [...service.getSyntacticDiagnostics(name), ...service.getSemanticDiagnostics(name),
    ...service.getSuggestionDiagnostics(name).filter(item => item.reportsUnnecessary)]
    .map(item => [item.start ?? 0, item.length ?? 0, ts.flattenDiagnosticMessageText(item.messageText, "\n"),
      item.category !== ts.DiagnosticCategory.Error]);
  const info = service.getQuickInfoAtPosition(name, caret);
  const documentation = info ? display(info.documentation) || null : null;
  const symbol = info ? display(info.displayParts) : null;
  const help = service.getSignatureHelpItems(name, caret, undefined);
  let signature = null;
  if (help?.items.length) {
    const item = help.items[help.selectedItemIndex];
    const parts = item.parameters.map((p,i) =>
      i === help.argumentIndex ? "[" + display(p.displayParts) + "]" : display(p.displayParts));
    signature = display(item.prefixDisplayParts) + parts.join(display(item.separatorDisplayParts)) +
      display(item.suffixDisplayParts) + (help.items.length > 1 ? " (" + help.items.length + " overloads)" : "");
  }
  const completions = [];
  if (complete) {
    let start = caret, end = caret;
    while (start > 0 && ts.isIdentifierPart(source.charCodeAt(start-1), ts.ScriptTarget.ES2020)) start--;
    while (end < source.length && ts.isIdentifierPart(source.charCodeAt(end), ts.ScriptTarget.ES2020)) end++;
    const prefix = source.slice(start, caret).toLowerCase();
    const list = service.getCompletionsAtPosition(name, caret, { includeCompletionsForModuleExports: false });
    const program = service.getProgram();
    const checker = program.getTypeChecker();
    const before = ts.findPrecedingToken(start, program.getSourceFile(name));
    const access = before?.parent;
    const receiver = access && ts.isPropertyAccessExpression(access)
      ? checker.getNonNullableType(checker.getTypeAtLocation(access.expression)) : null;
    const ranked = [];
    for (const item of list?.entries ?? []) {
      const label = item.name.toLowerCase();
      let score = label.indexOf(prefix);
      if (score < 0) {
        let cursor = 0;
        for (const ch of label) if (ch === prefix[cursor]) cursor++;
        if (cursor < prefix.length) {
          // Keep a transposed pair discoverable when correcting a misspelled identifier.
          let i = 0;
          while (i < prefix.length && label[i] === prefix[i]) i++;
          if (i + 1 >= prefix.length || prefix[i] !== label[i + 1] || prefix[i + 1] !== label[i] ||
              !label.startsWith(prefix.slice(i + 2), i + 2)) continue;
        }
        score = label.length + 50;
      }
      ranked.push({item, score});
    }
    ranked.sort((a, b) => a.score - b.score || a.item.sortText.localeCompare(b.item.sortText));
    for (const {item} of ranked) {
      const span = item.replacementSpan ?? {start, length: end-start};
      const member = receiver?.getProperty(item.name);
      let type = null, declaration = null, doc = null;
      if (member) {
        const value = checker.getTypeOfSymbolAtLocation(member, access);
        const calls = value.getCallSignatures();
        doc = display(member.getDocumentationComment(checker)) || null;
        if (calls.length) {
          type = checker.typeToString(calls[0].getReturnType());
          declaration = calls.map(sig => item.name + checker.signatureToString(sig)).join("\n");
        } else {
          type = checker.typeToString(value);
          declaration = item.name + ": " + type;
        }
      } else if (item.kind !== "keyword" && (list.isMemberCompletion || completions.length < 12)) {
        const detail = service.getCompletionEntryDetails(name, caret, item.name, {}, item.source, {}, item.data);
        if (detail) {
          declaration = display(detail.displayParts);
          doc = display(detail.documentation) || null;
          type = declaration.split(": ").pop();
        }
      }
      completions.push([item.name, item.insertText ?? item.name, span.start, span.length, item.kind, type, declaration, doc]);
    }
  }
  return JSON.stringify({colors, diagnostics, symbol, documentation, signature, completions});
}
