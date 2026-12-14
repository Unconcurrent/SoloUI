// A virtual TypeScript compiler host. Source and declarations arrive as strings.
function compileTypeScriptPackageJson(sources, entry, declarations) {
  return JSON.stringify(compileTypeScriptPackage(sources, entry, declarations));
}

function compileTypeScriptPackage(sources, entry, declarations) {
  const roots = ["/" + entry, ...Object.keys(declarations)];
  const files = new Map([...Object.entries(declarations), ...Object.entries(sources)]);
  const modules = Object.create(null);
  const options = {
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
    const result = program.emit();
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
