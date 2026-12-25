import type * as Monaco from 'monaco-editor';
import { Injectable, inject } from '@angular/core';
import { typings } from './angular-types';
import { Api } from './api';
import { CodeIssue } from './models';

type TypeScriptApi = typeof Monaco.typescript;
interface AmdRequire { (modules: string[], ready: (module: unknown) => void, failed: (error: unknown) => void): void; config(options: object): void }

/** Loads Monaco once, and connects it to the C# compiler in the studio. */
@Injectable({ providedIn: 'root' })
export class EditorService {
  private readonly api = inject(Api);
  private loading?: Promise<typeof Monaco>;

  load(): Promise<typeof Monaco> { return (this.loading ??= this.start()); }

  private async start() {
    await new Promise<void>((resolve, reject) => {
      const script = document.createElement('script');
      script.src = 'vs/loader.js';
      script.onload = () => resolve();
      script.onerror = () => reject(new Error('The editor could not be loaded.'));
      document.head.append(script);
    });
    const amd = (window as unknown as { require: AmdRequire }).require;
    amd.config({ paths: { vs: new URL('vs', document.baseURI).href } });
    const monaco = await new Promise<typeof Monaco>((resolve, reject) => amd(['vs/editor/editor.main'], module => resolve((module ?? (window as unknown as { monaco: unknown }).monaco) as typeof Monaco), reject));
    await document.fonts.load('14px "JetBrains Mono Variable"').catch(() => undefined);
    this.paint(monaco);
    this.teachCSharp(monaco);
    this.teachAngular(monaco);
    return monaco;
  }

  private paint(monaco: typeof Monaco) {
    monaco.editor.defineTheme('kestrel', {
      base: 'vs-dark', inherit: true,
      rules: [
        { token: '', foreground: 'dfe8ee' }, { token: 'comment', foreground: '8299a8', fontStyle: 'italic' }, { token: 'keyword', foreground: 'f0936c' },
        { token: 'string', foreground: 'e9cfa4' }, { token: 'number', foreground: 'f2c230' }, { token: 'type', foreground: '8cc4ea' }, { token: 'tag', foreground: 'f0936c' },
        { token: 'attribute.name', foreground: '8cc4ea' }, { token: 'attribute.value', foreground: 'e9cfa4' }, { token: 'operator', foreground: 'a3b5c2' }, { token: 'predefined', foreground: '8cc4ea' },
      ],
      colors: {
        'editor.background': '#151d24', 'editor.foreground': '#dfe8ee', 'editorLineNumber.foreground': '#4b6072', 'editorLineNumber.activeForeground': '#a3b5c2', 'editor.lineHighlightBackground': '#1c2730',
        'editor.selectionBackground': '#3d556a', 'editorCursor.foreground': '#f2c230', 'editorIndentGuide.background1': '#243039', 'editorWidget.background': '#1f2a34', 'editorWidget.border': '#4b6072',
        'editorSuggestWidget.selectedBackground': '#354655', 'editorHoverWidget.background': '#1f2a34', 'input.background': '#1a232c', 'scrollbarSlider.background': '#4b607266',
        'diffEditor.insertedTextBackground': '#58b98a26', 'diffEditor.removedTextBackground': '#ef6a5826', focusBorder: '#f2c230',
      },
    });
    monaco.editor.setTheme('kestrel');
  }

  private teachCSharp(monaco: typeof Monaco) {
    const kind = monaco.languages.CompletionItemKind;
    const kinds: Record<string, Monaco.languages.CompletionItemKind> = {
      method: kind.Method, property: kind.Property, field: kind.Field, class: kind.Class, interface: kind.Interface, enum: kind.Enum, enumMember: kind.EnumMember,
      struct: kind.Struct, keyword: kind.Keyword, variable: kind.Variable, namespace: kind.Module, extension: kind.Method, event: kind.Event, constant: kind.Constant,
    };
    monaco.languages.registerCompletionItemProvider('csharp', {
      triggerCharacters: ['.'],
      provideCompletionItems: async (model, position, _, token) => {
        const word = model.getWordUntilPosition(position);
        const items = await this.api.post<{ label: string; kind: string; detail: string; insert: string }[]>('code/complete', { code: model.getValue(), position: model.getOffsetAt(position) }).catch(() => []);
        if (token.isCancellationRequested) return { suggestions: [] };
        const range = { startLineNumber: position.lineNumber, endLineNumber: position.lineNumber, startColumn: word.startColumn, endColumn: word.endColumn };
        return { suggestions: items.map(i => ({ label: i.label, kind: kinds[i.kind] ?? kind.Text, detail: i.detail, insertText: i.insert, range })) };
      },
    });
    monaco.languages.registerHoverProvider('csharp', {
      provideHover: async (model, position) => {
        const info = await this.api.post<{ signature: string; summary: string | null } | null>('code/hover', { code: model.getValue(), position: model.getOffsetAt(position) }).catch(() => null);
        return info ? { contents: [{ value: '```csharp\n' + info.signature + '\n```' }, ...(info.summary ? [{ value: info.summary }] : [])] } : null;
      },
    });
  }

  private typescript(monaco: typeof Monaco): TypeScriptApi {
    const from = monaco as unknown as { typescript?: TypeScriptApi; languages: { typescript?: TypeScriptApi } };
    return (from.typescript ?? from.languages.typescript)!;
  }

  private teachAngular(monaco: typeof Monaco) {
    const ts = this.typescript(monaco);
    ts.typescriptDefaults.setCompilerOptions({
      target: ts.ScriptTarget.ES2020, module: ts.ModuleKind.CommonJS, moduleResolution: ts.ModuleResolutionKind.NodeJs, experimentalDecorators: true, importHelpers: false,
      strict: true, strictPropertyInitialization: false, useDefineForClassFields: false, noEmitOnError: false, lib: ['es2022', 'dom', 'dom.iterable'], allowNonTsExtensions: true,
    });
    ts.typescriptDefaults.setEagerModelSync(true);
    for (const [name, text] of Object.entries(typings)) ts.typescriptDefaults.addExtraLib(text, `file:///node_modules/${name}/index.d.ts`);
  }

  /** Type checks a file and turns it into JavaScript that the browser can run. */
  async build(model: Monaco.editor.ITextModel): Promise<{ script: string; issues: CodeIssue[] }> {
    const monaco = await this.load();
    const worker = await (await this.typescript(monaco).getTypeScriptWorker())(model.uri);
    const file = model.uri.toString();
    const [syntax, meaning, output] = await Promise.all([worker.getSyntacticDiagnostics(file), worker.getSemanticDiagnostics(file), worker.getEmitOutput(file)]);
    const text = (message: unknown): string => (typeof message === 'string' ? message : (message as { messageText: string }).messageText);
    const issues = [...syntax, ...meaning].filter(d => d.category === 1).map(d => {
      const start = model.getPositionAt(d.start ?? 0);
      const end = model.getPositionAt((d.start ?? 0) + (d.length ?? 1));
      return { severity: 'error', source: 'compiler', code: `TS${d.code}`, message: text(d.messageText), line: start.lineNumber, column: start.column, endLine: end.lineNumber, endColumn: end.column };
    });
    return { script: output.outputFiles.find((f: { name: string }) => f.name.endsWith('.js'))?.text ?? '', issues };
  }

  mark(monaco: typeof Monaco, model: Monaco.editor.ITextModel, issues: CodeIssue[]) {
    monaco.editor.setModelMarkers(model, 'studio', issues.map(i => ({
      severity: i.severity.toLowerCase() === 'error' ? monaco.MarkerSeverity.Error : i.severity.toLowerCase() === 'warning' ? monaco.MarkerSeverity.Warning : monaco.MarkerSeverity.Info,
      message: i.message, code: i.code, startLineNumber: i.line, startColumn: i.column, endLineNumber: i.endLine, endColumn: Math.max(i.endColumn, i.column + 1),
    })));
  }
}
