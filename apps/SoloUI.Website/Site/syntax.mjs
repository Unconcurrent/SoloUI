import { createHighlighterCore } from 'shiki/core';
import { createOnigurumaEngine } from 'shiki/engine/oniguruma';
import csharp from '@shikijs/langs/csharp';
import bash from '@shikijs/langs/bash';
import powershell from '@shikijs/langs/powershell';
import json from '@shikijs/langs/json';
import xml from '@shikijs/langs/xml';
import javascript from '@shikijs/langs/javascript';
import html from '@shikijs/langs/html';
import css from '@shikijs/langs/css';
import theme from '@shikijs/themes/dark-plus';
const languages=['csharp','bash','powershell','json','xml','javascript','html','css','text'];
const highlighter=await createHighlighterCore({themes:[theme],langs:[csharp,bash,powershell,json,xml,javascript,html,css],engine:createOnigurumaEngine(import('shiki/wasm'))});
const roles = new Map(Object.entries({
  '#DCDCAA':'call','#CE9178':'string','#569CD6':'declaration','#9CDCFE':'identifier',
  '#D4D4D4':'punctuation','#4EC9B0':'type','#B5CEA8':'number','#6A9955':'comment','#C586C0':'flow',
}));
const aliases = {cs:'csharp',csharp:'csharp',sh:'bash',shell:'bash',ps1:'powershell',console:'text',plaintext:'text'};
const escape = text => text.replace(/[&<>"']/g, c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
export function highlight(source, language='csharp') {
  const lang = aliases[language] ?? language;
  if (!languages.includes(lang) || lang==='text') return escape(source);
  const {tokens} = highlighter.codeToTokens(source,{lang,theme:'dark-plus'});
  return tokens.map(line=>line.map(token=>'<span class="syntax-'+(roles.get(token.color?.toUpperCase()) ?? 'punctuation')+'">'+escape(token.content)+'</span>').join('')).join('\n');
}
