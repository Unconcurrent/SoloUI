import { cp, mkdir, readdir, readFile, writeFile } from 'node:fs/promises';
import { dirname, join, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { brotliCompressSync, constants, gzipSync, zstdCompressSync } from 'node:zlib';
import MarkdownIt from 'markdown-it';
import { build } from 'esbuild';
import bashGrammar from '@shikijs/langs/bash';
import powershellGrammar from '@shikijs/langs/powershell';
import jsonGrammar from '@shikijs/langs/json';
import xmlGrammar from '@shikijs/langs/xml';
import javascriptGrammar from '@shikijs/langs/javascript';
import htmlGrammar from '@shikijs/langs/html';
import cssGrammar from '@shikijs/langs/css';
import { createHighlight } from './syntax.mjs';
const dir = dirname(fileURLToPath(import.meta.url));
const repo = resolve(dir, '../../..');
const option=name=>process.argv.includes(name)?process.argv[process.argv.indexOf(name)+1]:undefined;
const out = resolve(option('--output')??join(dir,'dist'));
const runtime=option('--runtime');
const read = path => readFile(path, 'utf8');
const runtimeLabel=runtime?await read(join(runtime,'soloui-build.txt')).then(s=>s.trim(),e=>{
 if(e.code==='ENOENT')return '';
 throw e;
}):'';
const esc = value => String(value).replace(/[&<>"']/g, c => ({
  '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;',
})[c]);
const slug = title => title.normalize('NFKD').toLowerCase().replace(/[^a-z0-9 -]/g, '').replace(/ /g, '-');
const html = (file, text) => writeFile(join(out, file), text, 'utf8');
const code = await createHighlight([bashGrammar,powershellGrammar,jsonGrammar,xmlGrammar,javascriptGrammar,htmlGrammar,cssGrammar]);

const groups = [
  ['Controls', 'controls', [
    ['runtime', 'Run a window, handle events and call platform services.'],
    ['actions-and-choices', 'Buttons, choice fields and validated forms.'],
    ['editing', 'Text, numbers and calendar dates.'],
    ['display', 'Labels, progress, dividers and other readouts.'],
    ['label', 'Wrap, trim and select text.'],
    ['checkbox', 'Change state artwork without changing behavior.'],
    ['item-views', 'Bind items and keyed records to lists, trees and tables.'],
    ['tabview', 'Switch, close and reorder pages.'],
    ['menus', 'Commands, keyboard navigation and context menus.'],
    ['dialogs', 'Modal windows, questions and file pickers.'],
    ['chart', 'Plot values, dates and rolling data.'],
    ['bar-chart', 'Give keyed category values to a built-in bar chart.'],
    ['media', 'Use bundled icons and bring your own images.'],
    ['designer', 'Inspect and edit a running window.'],
    ['web-view', 'Host pages with the platform’s web engine.'],
    ['terminal-control', 'Embed a terminal viewport in a window.'],
  ]],
  ['Components', 'components', [
    ['Button', 'Caption, styling and press behavior.'],
    ['audio', 'Play short sounds, tracks and live PCM streams.'],
  ]],
  ['Drawing', 'drawing', [
    ['canvas', 'Paint shapes, paths, text and images.'],
    ['gpu-window', 'Run a desktop OpenGL viewport beneath SoloUI controls.'],
    ['three', 'Build C# scenes with meshes, lights, instancing and shaders.'],
  ]],
];
const docs = [];
for (const [group, key, articles] of groups) {
  const files = await readdir(join(repo, 'docs', key));
  if (files.filter(name => name.endsWith('.md')).sort().join('\n') !==
      articles.map(([name]) => name + '.md').sort().join('\n')) {
    throw new Error('The documentation index does not match docs/' + key);
  }
  for (const [name, summary] of articles) {
    const source = join(repo, 'docs', key, name + '.md');
    docs.push({group, key, summary, source, url:'/docs/' + key + '/' + name.toLowerCase() + '/'});
  }
}
for (const [name, summary] of [
  ['inspection', 'Inspect running windows and automate input.'],
  ['control-descriptions', 'Expose roles, values and actions to assistive technology.'],
]) {
  docs.push({group:'Development', key:'development', source:join(repo,'docs',name+'.md'),
    url:'/docs/'+name+'/', summary});
}
docs.push({
  group:'Examples', summary:'Build the desktop Order editor from a local package.', key:'examples', source:join(repo,'apps','SoloUI.PackageConsumer','README.md'),
  url:'/docs/examples/package-consumer/',
});
const targets = new Map(docs.map(item => [item.source, item]));
const assetQueue = new Map();
const md = new MarkdownIt({html:false, linkify:false, typographer:false, highlight:code});
function linked(url, article) {
  if (/^([a-z][a-z\d+.-]*:|\/\/|#)/i.test(url)) return url;
  const [path, fragment] = url.split('#');
  const source = resolve(dirname(article.source), decodeURIComponent(path));
  const page = targets.get(source);
  if (page) return page.url + (fragment ? '#' + fragment : '');
  const example = source.startsWith(join(repo, 'docs') + sep) && source.endsWith('.cs');
  if (example || (source.startsWith(repo + sep) && /\.(png|webp|jpe?g|gif|svg)$/i.test(source))) {
    const route = '/docs/assets/' + relative(repo,source).split(sep).map(encodeURIComponent).join('/');
    assetQueue.set(route, source);
    return route;
  }
  throw new Error('Unmapped relative documentation target: ' + article.source + ' -> ' + url);
}
const openLink = md.renderer.rules.link_open ?? ((tokens, i, opts, _env, self) => self.renderToken(tokens, i, opts));
md.renderer.rules.link_open = (tokens, i, opts, env, self) => {
  tokens[i].attrSet('href', linked(tokens[i].attrGet('href'), env));
  return openLink(tokens, i, opts, env, self);
};
const renderImage = md.renderer.rules.image;
md.renderer.rules.image = (tokens, i, opts, env, self) => {
  tokens[i].attrSet('src', linked(tokens[i].attrGet('src'), env));
  return renderImage(tokens, i, opts, env, self);
};
for (const article of docs) {
  const tokens = md.parse(await read(article.source), article);
  if (tokens[0]?.tag !== 'h1' || tokens[1]?.type !== 'inline' || tokens[2]?.type !== 'heading_close')
    throw new Error('Missing first article title: ' + article.source);
  article.title = tokens[1].content;
  const counts = new Map();
  for (let i = 3; i < tokens.length - 1; i++) {
    if (tokens[i].type !== 'heading_open') continue;
    const base = slug(tokens[i + 1].content);
    const n = counts.get(base) ?? 0;
    counts.set(base, n + 1);
    tokens[i].attrSet('id', n ? base + '-' + n : base);
  }
  article.body = md.renderer.render(tokens.slice(3), md.options, article);
}
function browse(path) {
  const page = docs.find(page => page.url === '/docs/' + path + '/');
  if (!page) throw new Error('Unknown article: ' + path);
  return page.url;
}
const examples = resolve(dir,'../Examples');
const articleImages = {
  'controls/runtime':['article-runtime','The document count is visible before either link is used.'],
  'controls/actions-and-choices':['article-actions-and-choices','A button, choice field and checked option.'],
  'controls/editing':['article-editing','Two views share the same text document.'],
  'controls/display':['article-display','Progress and status are separate controls.'],
  'controls/label':['article-label','Text wraps inside the authored label width.'],
  'controls/checkbox':['article-checkbox','Heart artwork in checked and unchecked states.'],
  'controls/item-views':['data-phone','A keyed table with a million computed records.'],
  'controls/tabview':['article-tabview','Three named pages; Edited has a close action.'],
  'controls/menus':['article-menus','Open File to use the document commands.'],
  'controls/dialogs':['article-dialogs','Review changes to open a save decision with three responses.'],
  'controls/chart':['article-chart','Missing data leaves a gap in the plotted line.'],
  'controls/bar-chart':['article-bar-chart','Compare totals, signed changes and the same values as horizontal bars.'],
  'controls/media':['article-media','Lucide icons on ordinary buttons.'],
  'controls/designer':['hero-phone','The Grid after its Columns property changes to two.'],
  'controls/web-view':['article-web-view','An editable WebView with a stream-backed image and video.'],
  'controls/terminal-control':['article-terminal-control','Program-fed ANSI in TerminalControl. Type to echo locally.'],
  'components/button':['article-button','Primary, secondary and destructive actions.'],
  'components/audio':['article-audio','An application button connected to PCM playback.'],
  'drawing/canvas':['canvas-phone','Draw on the paper. Use the color swatch, brush slider and Clear.'],
};
await mkdir(out,{recursive:true});
await cp(join(dir,'fonts'),join(out,'fonts'),{recursive:true});
await cp(examples,join(out,'examples'),{recursive:true});
await cp(join(dir,'site.css'),join(out,'site.css'));
// The mark and the favicon set the browsers ask for by fixed names at the site root.
await cp(join(dir,'icon'),out,{recursive:true});
await cp(join(dir,'live.css'),join(out,'live.css'));
await cp(join(repo,'src/SoloUI/Platform/Browser'),join(out,'runtime'),{recursive:true,filter:p=>!p.endsWith('.cs')});
await cp(join(repo,'LICENSE'),join(out,'LICENSE.txt'));
for (const file of ['GridWindow.cs','GridWindow.Designer.cs'])
  await cp(join(dir,'..',file),join(out,'examples',file));
const sizes=new Map(Object.entries(JSON.parse(await read(join(dir,'dimensions.json')))));
let nextMount=0;
const mounts=[];
const slotKeys={'hero':'designer','hero-phone':'designer','hero-inspector':'inspector','hero-inspector-full':'inspector',
 'data-phone':'data','canvas-phone':'canvas'};
function live(key,alt,w,h,cls='',id='soloui-'+(++nextMount)) {
  mounts.push({id,key});
  return '<div class="live-slot '+cls+'" data-component="'+key+'" data-width="'+w+'" data-height="'+h+'" role="group" aria-label="'+esc(alt)+'" style="--logical-width:'+w+';--logical-height:'+h+'"><div class="live-root" id="'+id+'"></div><span class="live-status" role="status">'+esc(alt)+'</span></div>';
}
function image(name,alt,cls='') {
 const [w,h]=sizes.get(name)??[];
 if(!w)throw new Error('Missing dimensions '+name);
 const key=slotKeys[name]??name.replace(/^article-/,'');
 const scale=name==='article-web-view'?1:2;
 if(key==='menus')return live(key,alt,360,188,cls);
 if(key==='dialogs')return live(key,alt,440,200,cls);
 if(key==='runtime')return live(key,alt,w/scale,133,cls);
 if(key==='media')return live(key,alt,w/scale,148,cls);
 if(key==='canvas'||key==='bar-chart')return output(key,alt);
 return live(key,alt,w/scale,h/scale,cls);
}
function output(key,alt) {
 const [w,h]=sizes.get(key+'-phone');
 const [dw,dh]=sizes.get(key);
 return live(slotKeys[key]??key,alt,dw/2,dh/2,'responsive-slot')
   .replace('data-height="'+dh/2+'"','data-height="'+dh/2+'" data-phone-width="'+w/2+'" data-phone-height="'+h/2+'"')
   .replace('style="','style="--phone-width:'+w/2+';--phone-height:'+h/2+';');
}
const downloadIcon=(await read(join(repo,'src/SoloUI/Drawing/LucideAssets/download.svg')))
  .replace('<svg','<svg class="download-icon" aria-hidden="true" focusable="false"');
function source(text,path,label='C#',full='Full program'){
  return '<figure class="source"><figcaption><span>'+esc(label)+'</span><a href="/examples/'+path+
    '" download>'+esc(full)+' '+downloadIcon+'</a></figcaption><pre tabindex="0"><code class="language-csharp">'+code(text,'csharp')+'</code></pre></figure>';
}
function short(program,start,end){
  const lines=program.split(/\r?\n/);
  const at=lines.findIndex(l=>l.trim()===start), until=lines.findIndex((l,i)=>i>at&&l.trim()===end);
  if(at<0||until<=at)throw new Error('Excerpt '+start);
  const indent=lines[at].match(/^\s*/)[0].length;
  return lines.slice(at,until).map(l=>l.slice(indent)).join('\n').trimEnd();
}
const programs = Object.fromEntries(await Promise.all(['Layout','Text','Canvas','BarChart','Data','Commands','FirstWindow']
  .map(async k=>[k,await read(join(examples,k+'.cs'))])));
const snippets={
  Layout:short(programs.Layout,'var tools = new StackPanel','var draft = new Panel'),
  Text:short(programs.Text,'var editor = new TextArea','var reset = new Button { Text = "Reset draft", Style = ButtonStyle.Secondary };'),
  Canvas:short(programs.Canvas,'private void Start(PointF point)','protected override TouchGestures SupportedTouchGestures => TouchGestures.Drag;'),
  BarChart:short(programs.BarChart,'var chart = new BarChart','var next = new Button { Name = "NextData", Text = "Compare weeks", Style = ButtonStyle.Secondary };'),
  Data:short(programs.Data,'var table = new TableView','return table;'),
  Commands:short(programs.Commands,'var queue = new Button','var actions = new StackPanel'),
};
const authoredWorkbench=await read(join(dir,'../WorkbenchWindow.Designer.cs'));
await cp(join(dir,'../WorkbenchWindow.Designer.cs'),join(out,'examples','WorkbenchWindow.Designer.cs'));
await cp(join(dir,'../WorkbenchWindow.cs'),join(out,'examples','WorkbenchWindow.cs'));
const workbenchAssignment=authoredWorkbench.split(/\r?\n/).find(line=>line.trimStart().startsWith('tray.Size = ')).trim();
const tagline='WinForms, but for every platform: Windows, macOS, Linux on Wayland and X11, and the browser.';
function frame(title,active,content,cls=''){
 return '<!doctype html><html lang="en" data-soloui-momentum><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">'+
 '<meta name="description" content="'+esc(tagline)+'">'+
 '<meta name="color-scheme" content="light"><link rel="icon" href="/favicon.svg" type="image/svg+xml"><link rel="icon" href="/favicon-32.png" sizes="32x32" type="image/png"><link rel="apple-touch-icon" href="/apple-touch-icon.png"><link rel="manifest" href="/site.webmanifest"><meta name="theme-color" content="#183129"><title>'+esc(title)+'</title><link rel="stylesheet" href="/site.css"><link rel="stylesheet" href="/live.css"><script type="module" src="/live.js"></script></head><body class="'+cls+'">'+
 '<header class="site-head"><div class="wrap"><a class="wordmark" href="/">SoloUI</a>'+
 '<nav aria-label="Main"><a href="/"'+(active==='home'?' aria-current="page"':'')+'>Home</a><a href="/#components">Components</a><a href="/apps/"'+(active==='apps'?' aria-current="page"':'')+'>Apps</a><a href="/docs/"'+
 (active==='docs'?' aria-current="page"':'')+'>Docs</a><a href="https://github.com/Unconcurrent/SoloUI">GitHub &#8599;</a></nav></div></header><main>'+content+'</main>'+
 '<footer><div class="wrap"><a class="wordmark" href="/">SoloUI</a><p>C# · .NET 10+ · Windows, macOS, Linux &amp; browser'+
 (runtimeLabel?' · '+esc(runtimeLabel):'')+'</p>'+
 '<a href="/LICENSE.txt">MIT / Sologub</a></div></footer></body></html>';
}
const hero='<section class="opening"><div class="wrap"><div class="opening-title">'+
 '<h1>One UI to rule them all.</h1><p>'+esc(tagline)+'</p></div>'+
 designerWorkbench(true)+'</div></section>';
const canvas='<section class="canvas-section" id="canvas"><div class="wrap"><div class="canvas-heading"><p class="eyebrow">01 / Drawing</p>'+
 '<h2>Canvas</h2><p>Draw right on the paper.<br> Pick an ink color and brush width, then clear and start again.</p></div>'+
 '<figure class="canvas-output">'+output('canvas','An interactive PaintBox with ink color, brush size and Clear.')+'</figure>'+
 '<div class="canvas-caption">'+source(snippets.Canvas,'Canvas.cs','Paint retained strokes')+
 '<a class="text-link" href="'+browse('drawing/canvas')+'">Drawing with Canvas ↗</a></div></div></section>';
const data='<section class="ledger-section wrap" id="data"><div class="ledger-heading"><div><p class="eyebrow">02 / Records</p>'+
 '<h2>1,000,000</h2><p>Keyed rows. Values computed on demand.</p></div><a class="text-link" href="'+browse('controls/item-views')+'">Lists & tables ↗</a></div>'+
 '<div class="ledger-body"><figure>'+output('data','An Inventory table showing record numbers, stock counts and its scrollbar.')+
 '<figcaption>Inventory / Record and Stock / one million rows</figcaption></figure>'+
 source(snippets.Data,'Data.cs','Bind the source')+'</div>'+
 '<article class="bar-specimen"><div><h3>BarChart</h3><p>Give it categories and values. Switch direction or compare weeks to see zero and signed values.</p>'+
 '<a class="text-link" href="'+browse('controls/bar-chart')+'">BarChart reference ↗</a></div><figure>'+
 output('bar-chart','The built-in BarChart displays review hours. Compare weeks and switch to horizontal bars.')+'</figure>'+
 source(snippets.BarChart,'BarChart.cs','Supply the data')+'</article></section>';
const small='<section class="everyday wrap" id="everyday"><header><p class="eyebrow">03 / Everyday controls</p><h2>Arrange. Write. Act.</h2></header>'+
 '<article class="layout-specimen" id="layout"><div class="specimen-label"><h3>Layout</h3><p>Change the release grid from three columns to one. The draft below moves with it.</p>'+
 '<a href="'+browse('controls/display')+'">Placement & display ↗</a></div><figure>'+output('layout','Notes, Checks and Reset tools beside an editable release document and its status.')+'</figure>'+
 source(snippets.Layout,'Layout.cs','Place a control')+'</article>'+
 '<div class="text-command-spread"><article class="text-specimen" id="text"><h3>Text</h3><p>A draft with a live line count and one action to restore it.</p>'+
 '<figure>'+output('text','Release notes in a TextArea with a Reset draft button.')+'</figure>'+source(snippets.Text,'Text.cs','Edit the draft')+
 '<a href="'+browse('controls/editing')+'">Text & value entry ↗</a></article>'+
 '<article class="command-specimen" id="commands"><h3>Commands</h3><p>Queue a build to update the count and select the new item.</p><figure>'+
 output('commands','Queue build and Clear actions above two queued builds.')+'</figure>'+source(snippets.Commands,'Commands.cs','Action & result')+
 '<a href="'+browse('components/button')+'">Buttons & actions ↗</a></article></div></section>';
const homeEnd='<section class="home-start"><div class="wrap"><p class="eyebrow">Start building</p><h2>Your first window.</h2>'+
 '<p>Complete source and setup, from a SoloUI checkout.</p><a class="action-link" href="/docs/">Open the handbook ↗</a></div></section>';
import {catalogGeometry} from './catalog-geometry.mjs';
const catalogSpacing=catalogGeometry;
const catalogHeight=groups=>2*catalogSpacing.Inset+(groups.length-1)*catalogSpacing.Gap+
  groups.reduce((height,rows)=>height+catalogSpacing.Heading+rows.reduce((a,b)=>a+b,0),0);
const narrowHeight=catalogHeight(catalogGeometry.Narrow),wideHeight=catalogHeight(catalogGeometry.Wide);
const catalogSlot=live('components','Complete interactive SoloUI Components window',960,narrowHeight,'components-window')
  .replace('style="','style="--catalog-narrow-height:'+narrowHeight+'px;--catalog-wide-height:'+wideHeight+'px;');
const audioTrack=option('--audio-track')??'/audio/el-magicia.m4a';
if (!option('--audio-track')) {
 await mkdir(join(out,'audio'),{recursive:true});
 await cp(join(dir,'audio','el-magicia.m4a'),join(out,'audio','el-magicia.m4a'));
 await mkdir(join(out,'licenses'),{recursive:true});
 await cp(join(dir,'audio','NOTICE.md'),join(out,'licenses','el-magicia.md'));
}
const components='<section class="components-section wrap" data-audio-track="'+esc(audioTrack)+'" id="components"><header><p class="eyebrow">04 / The live library</p>'+
 '<h2>Components</h2><p>Arrange a window, edit values, try commands, browse records and draw. These are SoloUI controls you can use right here.</p>'+
 '<a href="/docs/controls/designer/#workbench">Try the Designer workbench ↗</a></header>'+
 catalogSlot+'</section>';
await html('index.html',frame('SoloUI — '+tagline,'home',hero+canvas+data+small+components+homeEnd,'home'));

// Programs in this repository. Every picture is a capture of the program itself, at two pixels per unit.
const tree='https://github.com/Unconcurrent/SoloUI/tree/master/';
const apps=[
 {id:'showcase',name:'Component Showcase',layout:'pair',
  text:'Every stock control on a page of its own, in light and dark: charts, a table of a million records, virtual lists, menus, dialogs and PDF export. One native window, the same on Windows, macOS and Linux.',
  images:[['showcase-chart-light',960,640,'The Chart page in the light theme, with two series plotted by hour.'],
          ['showcase-table-dark',960,640,'The TableView page in the dark theme, listing inventory records.']],
  links:[['Source',tree+'apps/SoloUI.ComponentShowcase'],['Try the controls live','/#components']]},
 {id:'soloterm',name:'SoloTerm',layout:'single',
  text:'A terminal with tabs, split panes, search and extensions. The tab strip, the panes and the character grid are all SoloUI, rendered on the CPU.',
  images:[['soloterm',960,600,'SoloTerm with three tabs and three panes: a git history with the search bar open on a match, a build log and a file listing.']],
  links:[['Download','https://soloterm.seriousbit.com'],['Source',tree+'apps/SoloUI.Terminal'],['Embed the grid','/docs/controls/terminal-control/']]},
 {id:'designer',name:'Designer',layout:'workbench',
  text:'Press F12 in a running window to edit it. Drag a control from the Toolbox, move and resize it on the window itself, and change its properties in the Inspector. The Designer writes the C# partial class you would have typed.',
  images:[['designer-toolbox',380,560,'The Toolbox, listing controls with a working preview of each.'],
          ['designer-window',440,300,'A window in design mode with its button selected.'],
          ['designer-inspector',340,520,'The Inspector, showing the selected button\u2019s text, location and size.']],
  links:[['Source',tree+'src/SoloUI.Designer'],['Try the workbench live','/#workbench'],['Read the guide','/docs/controls/designer/']]},
 {id:'orders',name:'Order editor',layout:'pair',
  text:'A small business form: pages with back and forward history, a keyed table and a shared text document. The same source runs as a native window and in the browser.',
  images:[['order-list',640,460,'The order list, a table of orders with their status.'],
          ['order-edit',640,460,'The order form, with a name field and a notes editor.']],
  links:[['Desktop source',tree+'apps/SoloUI.PackageConsumer'],['Browser source',tree+'apps/SoloUI.BrowserConsumer'],['Build it','/docs/examples/package-consumer/']]},
];
await mkdir(join(out,'apps'),{recursive:true});
await cp(join(dir,'apps'),join(out,'apps'),{recursive:true});
const link=([label,href])=>'<a href="'+href+'">'+esc(label)+(href.startsWith('/')?'':' &#8599;')+'</a>';
await html('apps/index.html',frame('Apps \u2014 SoloUI','apps',
 '<section class="apps-opening"><div class="wrap"><p class="eyebrow">Built with SoloUI</p><h1>Real programs, one library.</h1>'+
 '<p>Each of these ships in the SoloUI repository. The pictures are the programs themselves.</p></div></section>'+
 apps.map(({id,name,layout,text,images,links})=>
 '<section class="app wrap" id="'+id+'"><header><h2>'+esc(name)+'</h2><p>'+esc(text)+'</p><p class="app-links">'+links.map(link).join('')+'</p></header>'+
 '<div class="app-shots '+layout+'">'+images.map(([file,w,h,alt])=>
  '<img src="/apps/'+file+'.webp" width="'+w+'" height="'+h+'" alt="'+esc(alt)+'" loading="lazy" decoding="async">').join('')+
 '</div></section>').join(''),'apps-page'));

const setup=`dotnet new console -n FirstWindow -f net10.0
cd FirstWindow
dotnet add reference ../src/SoloUI/SoloUI.csproj`;
await cp(join(examples,'FirstWindow.cs'),join(out,'examples','Program.cs'));
const firstWindow='<section class="first-window wrap" id="first-window"><header><p class="eyebrow">The SoloUI handbook</p>'+
 '<h1>Your first window.</h1><p>A label, a button and an event. Start here.</p></header>'+
 '<div class="recipe"><div class="recipe-actions"><figure>'+image('first-window','A first SoloUI window says Ready to build and offers a Build button.')+
 '<figcaption>Click Build. The label changes to Build queued.</figcaption></figure>'+
 '<div class="recipe-setup"><p class="step-number">01 / Set up</p><p>Install the .NET 10 SDK or later. From the root of a SoloUI source checkout:</p>'+
 '<pre tabindex="0"><code class="language-sh">'+code(setup,'sh')+'</code></pre>'+
 '<p>Restore downloads the library&#8217;s NuGet dependencies.</p></div>'+
 '<div class="recipe-save"><p class="step-number">02 / Replace Program.cs</p><p>Replace the existing file with the complete source shown here, or <a download href="/examples/Program.cs">download Program.cs '+downloadIcon+'</a>. Do not add a second entry point.</p></div>'+
 '<div class="recipe-run"><p class="step-number">03 / Run</p><pre><code class="language-sh">'+code('dotnet run -c Release','sh')+'</code></pre>'+
 '<p>Windows uses the STA entry point. macOS uses the process main thread. Linux selects the desktop session backend.</p></div></div>'+
 source(programs.FirstWindow,'Program.cs','Complete Program.cs','Download Program.cs')+'</div></section>';
function docList(items){
 return '<ul class="chapter-list">'+items.map(x=>'<li><a href="'+x.url+'"><strong>'+esc(x.title)+'</strong><span>'+esc(x.summary??'')+'</span></a></li>').join('')+'</ul>';
}
const learning='<section class="learning-paths wrap"><p class="eyebrow">Continue with</p><div>'+
 '<a href="'+browse('controls/actions-and-choices')+'"><span>01</span>Build a UI<small>Controls, choices and layout.</small></a>'+
 '<a href="'+browse('controls/editing')+'"><span>02</span>Work with text<small>Documents, input and selection.</small></a>'+
 '<a href="'+browse('drawing/canvas')+'"><span>03</span>Draw with Canvas<small>Shapes, images and custom output.</small></a></div>'+
 '<p class="components-crosslink"><a href="/#components">Open the live Components window ↗</a></p></section>';
const reference='<section class="reference wrap"><h2>Reference</h2><div class="reference-columns">'+[...new Set(docs.map(item=>item.key))].map(key=>
 '<section><h3>'+docs.find(x=>x.key===key).group+'</h3>'+docList(docs.filter(x=>x.key===key))+'</section>').join('')+'</div></section>';
await mkdir(join(out,'docs'),{recursive:true});
await html('docs/index.html',frame('Handbook — SoloUI','docs',firstWindow+learning+reference,'docs'));
function art(item){
 const entry=articleImages[item.url.slice(6,-1)];
 if(!entry)return '';
 const companion=item.url==='/docs/controls/designer/'?live('inspector','Window designer Inspector',330,185)+'<div class="designer-actions" aria-label="Designer actions"></div>':'';
 return '<figure class="article-specimen">'+image(entry[0],entry[1])+companion+'<figcaption>'+esc(entry[1])+'</figcaption></figure>';
}
function designerWorkbench(home=false) {
 const window=live('designer','Editable Release Desk design surface',444,home?360:320)
   .replace('data-component=','data-workbench="true" data-source-statement="tray.Size" data-source-file="WorkbenchWindow.Designer.cs" data-component=');
 const element=mounts.at(-1).id;
 const inspector=live('inspector','Complete Designer Inspector',330,home?360:500);
 const toolbox=live('toolbox','Designer Toolbox',300,home?360:380,'',element+'-toolbox');
 const mode='<button type="button" class="design-mode" role="switch" aria-checked="true" disabled>'+
   '<span class="switch-track"></span>Designer mode <kbd>F12</kbd></button>';
 const intro=home?'':'<header><p class="eyebrow">Live authoring</p><h2>Designer workbench</h2></header>';
 return '<section class="designer-workbench" id="workbench">'+intro+
   '<div class="workbench-bar">'+mode+'<p class="mode-help" role="status">Drag a component from the Toolbox or select one to edit.</p>'+
   '<div class="designer-actions" aria-label="Designer actions"></div></div>'+
   '<div class="workbench-surfaces"><section><h3>Toolbox</h3>'+toolbox+paneGrip('Toolbox')+'</section>'+
   '<section><h3>Release Desk</h3>'+window+paneGrip('Release Desk')+'</section><section><h3>Inspector</h3>'+inspector+paneGrip('Inspector')+'</section></div>'+
   (home?'':'<div class="workbench-changes"><h3>Live layout changes</h3><pre><code>'+code(workbenchAssignment,'csharp')+'</code></pre></div>')+
   '<div class="hero-source workbench-source">'+
   source(authoredWorkbench,'WorkbenchWindow.Designer.cs','Generated C#','Download current C#')+'</div></section>';
}
function paneGrip(label) {
 return '<button type="button" class="workbench-resize" aria-label="Resize '+label+'" title="Drag to resize or use the arrow keys">Resize pane <span aria-hidden="true">↘</span></button>';
}
for(const item of docs){
 const peers=docs.filter(x=>x.key===item.key);
 const paragraphs=[...item.body.matchAll(/<p>[\s\S]*?<\/p>/g)].map(x=>x[0]);
 const firstParagraph=item.url==='/docs/controls/editing/' ? paragraphs.find(x=>x.startsWith('<p>Two views can share')) : paragraphs[0];
 const rest=firstParagraph ? item.body.replace(firstParagraph,'') : item.body;
 const specimen=art(item);
 let prose=rest;
 if(item.url==='/docs/controls/editing/'){
   prose='<h2 data-editorial>Text controls</h2>'+prose;
   prose=prose.replace('<p>An editable view exposes','<h2 data-editorial>Editing and selection</h2><p>An editable view exposes');
   prose=prose.replace('<p><code>NumericBox</code>','<h2 data-editorial>Numbers and dates</h2><p><code>NumericBox</code>');
 }
 const download=item.url==='/docs/controls/bar-chart/'?source(snippets.BarChart,'BarChart.cs','Live example'):
   item.url==='/docs/drawing/canvas/'?source(snippets.Canvas,'Canvas.cs','Live example'):'';
 const original=(specimen&&firstParagraph)?
 '<div class="article-opening">'+specimen+'<div class="article-intro">'+firstParagraph+'</div></div><div class="article-prose">'+
 download+prose+'</div>':item.body;
 const workbench=item.url==='/docs/controls/designer/'?designerWorkbench():'';
 const nav='<aside class="article-nav"><p class="eyebrow">'+item.group+'</p><ul>'+peers.map(x=>
 '<li><a href="'+x.url+'"'+(x===item?' aria-current="page"':'')+'>'+esc(x.title)+'</a></li>').join('')+
 '</ul><a class="handbook-return" href="/docs/">← Handbook</a></aside>';
 const main='<div class="wrap article-shell"><p class="article-crumb"><a href="/docs/">Handbook</a> / '+item.group+'</p>'+
 '<h1>'+esc(item.title)+'</h1><div class="article-layout"><article class="article-body" data-source="'+esc(relative(repo,item.source).split(sep).join('/'))+
 '">'+original+'<p class="article-back"><a href="/docs/">← All documentation</a></p></article>'+nav+'</div>'+workbench+'</div>';
 await mkdir(join(out,item.url.slice(1)),{recursive:true});
 await html(item.url.slice(1)+'index.html',frame(item.title+' — SoloUI','docs',main,'article-page'));
}
for(const [url,path] of assetQueue){
 const dest=join(out,decodeURIComponent(url).slice(1));
 await mkdir(dirname(dest),{recursive:true});
 await cp(path,dest);
}
await writeFile(join(out,'articles.json'),JSON.stringify(docs.map(({title,url,source,body})=>({title,url,source:relative(repo,source).split(sep).join('/'),body})),null,2));
console.log('Built Home, handbook and '+docs.length+' reference articles.');

await writeFile(join(out,'mount-inventory.json'),JSON.stringify(mounts,null,2));

if(runtime){
 await cp(resolve(runtime),join(out,'runtime'),{recursive:true});
 await cp(join(dirname(resolve(runtime)),'licenses'),join(out,'licenses'),{recursive:true});
}
await build({entryPoints:[join(dir,'live.mjs')],bundle:true,format:'esm',outfile:join(out,'live.js'),external:['/runtime/*']});
await build({entryPoints:[join(dir,'designer-syntax.mjs')],bundle:true,format:'esm',outfile:join(out,'syntax.js')});

// Check the assembled output, including runtime files and anything left by a previous build.
for (const name of await readdir(out,{recursive:true})) {
  if (/^syntax[\\/]/.test(name)) throw new Error('Stale browser highlighter. Build into an empty folder.');
  if (!/\.(?:[cm]?js|html?|css|svg|json|map|txt|md|cs|xml)$/i.test(name)) continue;
  const text = await read(join(out,name));
  if (/data:[^,\s"']*;base64,[A-Za-z0-9+/]/i.test(text) ||
      /\batob\s*\(\s*["'\x60][A-Za-z0-9+/]/.test(text) ||
      /[A-Za-z0-9+/_-]{512,}/.test(text)) {
    throw new Error('Embedded binary in '+name+'. Ship binary resources as separate files.');
  }
}

// Encode final bytes only. Keep media seekable and bound peak memory to a single asset.
for (const name of await readdir(out,{recursive:true})) {
  if (!/\.(?:wasm|[cm]?js|json|css|html|svg)$/i.test(name)) continue;
  const path=join(out,name);
  const bytes=await readFile(path);
  await writeFile(path+'.gz',gzipSync(bytes,{level:9}));
  await writeFile(path+'.br',brotliCompressSync(bytes,{params:{
    [constants.BROTLI_PARAM_QUALITY]:11,
    [constants.BROTLI_PARAM_LGWIN]:24
  }}));
  await writeFile(path+'.zst',zstdCompressSync(bytes,{params:{
    [constants.ZSTD_c_compressionLevel]:22,
    // HTTP zstd decoders require a window no larger than 8 MiB.
    [constants.ZSTD_c_windowLog]:23
  }}));
}
