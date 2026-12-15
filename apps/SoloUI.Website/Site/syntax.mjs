import { createHighlighterCore } from 'shiki/core';
import { createJavaScriptRegexEngine } from 'shiki/engine/javascript';
import csharp from '@shikijs/langs/csharp';
import theme from '@shikijs/themes/dark-plus';
const languages=['csharp','bash','powershell','json','xml','javascript','html','css','text'];
export async function createHighlight(additional = []) {
  const highlighter=await createHighlighterCore({themes:[theme],langs:[csharp,...additional],engine:createJavaScriptRegexEngine()});
  return (source,language='csharp')=>highlight(highlighter,source,language);
}
const roles = new Map(Object.entries({
  '#DCDCAA':'call','#CE9178':'string','#569CD6':'declaration','#9CDCFE':'identifier',
  '#D4D4D4':'punctuation','#4EC9B0':'type','#B5CEA8':'number','#6A9955':'comment','#C586C0':'flow',
}));
const aliases = {cs:'csharp',csharp:'csharp',sh:'bash',shell:'bash',ps1:'powershell',console:'text',plaintext:'text'};
const escape = text => text.replace(/[&<>"']/g, c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
function highlight(highlighter,source,language) {
  const lang = aliases[language] ?? language;
  if (!languages.includes(lang) || lang==='text') return escape(source);
  const {tokens} = highlighter.codeToTokens(source,{lang,theme:'dark-plus'});
  return tokens.map(line=>line.map(token=>'<span class="syntax-'+(roles.get(token.color?.toUpperCase()) ?? 'punctuation')+'">'+escape(token.content)+'</span>').join('')).join('\n');
}
