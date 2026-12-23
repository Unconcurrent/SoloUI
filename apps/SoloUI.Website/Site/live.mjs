import {changedDeclarations} from './generated-source.mjs';
const slots = [...document.querySelectorAll('.live-slot')];
const sources = new Map();
const initialStatements = new Map();
const pendingHighlights = new WeakMap();
let runtimePromise;
const loading = new Set();
let share = 0, started = false;
// Without a share the bar is indeterminate: compiling and starting have no measurable progress.
function progress(slot, message, share) {
  const status=slot.querySelector('.live-status');
  if(!status) return;
  let bar=status.querySelector('progress');
  if(!bar) {
    bar=document.createElement('progress');
    bar.setAttribute('aria-label',slot.getAttribute('aria-label') || 'Loading example');
    status.replaceChildren(document.createElement('span'),bar);
  }
  status.firstChild.textContent=message;
  if(share===undefined) bar.removeAttribute('value'); else bar.value=share;
}
function downloading() {
  const percent=Math.floor(share*100);
  return share<1 ? ['Loading SoloUI · '+percent+'%',share] : ['Starting SoloUI…'];
}
function received(value) {
  const changed=Math.floor(value*100)!==Math.floor(share*100) || value===1;
  share=value;
  if(changed) for(const slot of loading) progress(slot,...downloading());
}
function failed(slot) {
  slot.dataset.state='failed';
  const retry=document.createElement('button');
  retry.type='button'; retry.textContent='Retry';
  retry.onclick=()=>location.reload();
  slot.querySelector('.live-status')?.replaceChildren('Could not load this example.',retry);
}
const designerComposition = slot => slot.closest('.article-specimen,.designer-workbench');
const fit = slot => {
  const root = slot.querySelector('.live-root');
  if (slot.dataset.component === 'components') {
    // CSS has already reserved the exact selected viewport, even without a runtime.
    const columns=Number(getComputedStyle(slot).getPropertyValue('--catalog-columns'));
    if (slot.dataset.state==='ready') window.soloUI.host.ConfigureComponents(root.id,columns);
    return {width:slot.clientWidth,height:slot.clientHeight,columns};
  }
  const phone = matchMedia('(max-width:760px)').matches;
  const workbench = slot.closest('.workbench-surfaces');
  const requestedWidth = Number(phone && slot.dataset.phoneWidth || slot.dataset.width);
  // Resize the workbench's real client area, keeping its tools at readable native scale.
  if (workbench) slot.style.maxWidth = `calc(${requestedWidth}px + 2px)`;
  const width = workbench ? Math.max(1,slot.clientWidth) : requestedWidth;
  const height = phone && workbench && slot.dataset.component==='toolbox' && !slot.dataset.resized ?
    200 : Number(phone && slot.dataset.phoneHeight || slot.dataset.height);
  slot.style.setProperty('--logical-width',width);
  slot.style.setProperty('--logical-height',height);
  root.style.transform = `scale(${slot.clientWidth/width})`;
  return {width,height};
};
for (const slot of slots) { fit(slot); new ResizeObserver(()=>fit(slot)).observe(slot); }
for (const grip of document.querySelectorAll('.workbench-resize')) {
 const pane=grip.previousElementSibling;
 const paneWidth=()=>Number(pane.style.getPropertyValue('--logical-width'));
 let drag;
 const size=(width,height)=>{
   pane.dataset.resized='true';
   pane.dataset.width=Math.round(Math.max(180,Math.min(720,width)));
   pane.dataset.height=Math.round(Math.max(180,Math.min(760,height)));
   fit(pane);
 };
 grip.addEventListener('pointerdown',event=>{
   if(event.button!==0)return;
   drag={id:event.pointerId,x:event.clientX,y:event.clientY,width:paneWidth(),height:+pane.dataset.height};
   grip.setPointerCapture(event.pointerId);
 });
 grip.addEventListener('pointermove',event=>{
   if(drag?.id===event.pointerId)size(drag.width+event.clientX-drag.x,drag.height+event.clientY-drag.y);
 });
 const finish=event=>{
   if (drag?.id!==event.pointerId) return;
   if (event.type==='pointercancel') size(drag.width,drag.height);
   drag=undefined;
 };
 for(const event of ['pointerup','pointercancel','lostpointercapture'])grip.addEventListener(event,finish);
 grip.addEventListener('keydown',event=>{
   if(event.key==='Escape'&&drag){size(drag.width,drag.height);grip.releasePointerCapture(drag.id);drag=undefined;return;}
   const deltas={ArrowLeft:[-1,0],ArrowRight:[1,0],ArrowUp:[0,-1],ArrowDown:[0,1]};
   if(!Object.hasOwn(deltas,event.key))return;
   event.preventDefault();
   const [dx,dy]=deltas[event.key], step=event.shiftKey?32:8;
   size((dx ? paneWidth() : +pane.dataset.width)+dx*step,+pane.dataset.height+dy*step);
 });
}
let syntaxWorker, nextHighlight = 0;
const targets = new Map();

function showCSharp(target, text) {
  if (!target) return;
  text = text.replaceAll('\r\n','\n');
  if (target.textContent===text && (target.childElementCount || pendingHighlights.has(target))) return;
  target.textContent=text;
  if (pendingHighlights.has(target)) return;
  if (!syntaxWorker) {
    syntaxWorker = new Worker('/syntax.js',{type:'module'});
    syntaxWorker.onmessage = ({data:{id,html}}) => {
      const {target,text} = targets.get(id);
      targets.delete(id);
      pendingHighlights.delete(target);
      if (!target.isConnected) return;
      if (target.textContent===text) target.innerHTML=html;
      else showCSharp(target,target.textContent);
    };
    syntaxWorker.onerror = error => {
      console.error('Code highlighting',error);
      for (const {target} of targets.values()) pendingHighlights.delete(target);
      targets.clear();
      syntaxWorker.terminate();
      syntaxWorker = null;
    };
  }
  const id = ++nextHighlight;
  pendingHighlights.set(target,id);
  targets.set(id,{target,text});
  syntaxWorker.postMessage({id,text});
}
function sourceChanged(element,source,statementsJson) {
  sources.set(element,source);
  const statements=JSON.parse(statementsJson);
  if(!initialStatements.has(element))initialStatements.set(element,statements);
  const slot=document.getElementById(element)?.closest('.live-slot');
  if (!slot) return;
  const composition=designerComposition(slot) ?? slot.parentElement;
  const target=composition.querySelector('.hero-source code');
  if (target) {
    const changes=changedDeclarations(initialStatements.get(element),statements,slot.dataset.sourceStatement||'steps.Columns');
    showCSharp(composition.querySelector('.workbench-changes code'),changes);
    showCSharp(target,slot.dataset.workbench ? source : changes);
    const link=composition.querySelector('.hero-source a[download]');
    if(link) {
      if(link.dataset.objectUrl) URL.revokeObjectURL(link.dataset.objectUrl);
      link.href=URL.createObjectURL(new Blob([source],{type:'text/plain;charset=utf-8'}));
      link.dataset.objectUrl=link.href; link.download=slot.dataset.sourceFile||'GridWindow.Designer.cs';
    }
  }
}
function runtime() {
  return runtimePromise ??= (async()=> {
    const {dotnet}=await import('/runtime/_framework/dotnet.js');
    const {startSoloUI}=await import('/runtime/soloui-browser.js');
    const managed=await startSoloUI(dotnet.withMainAssembly("SoloUI.Website"),received);
    managed.setModuleImports('soloui-website',{sourceChanged,
      audioAddress:()=>new URL(document.querySelector('[data-audio-track]')?.dataset.audioTrack || '/audio/el-magicia.m4a',location.href).href,
      helpAddress:()=>new URL('/docs/',location.href).href, chooseImage() {
      return new Promise(resolve=>{
        const input=document.createElement('input');input.type='file';input.accept='image/png,image/jpeg';
        input.hidden=true;document.body.append(input);
        const finish=value=>{input.remove();resolve(value);};
        input.oncancel=()=>finish('');
        input.onchange=async()=>{
          const file=input.files?.[0]; if(!file){finish('');return;}
          const reader=new FileReader();reader.onload=()=>finish(String(reader.result).split(',')[1]??'');
          reader.onerror=()=>finish('');reader.readAsDataURL(file);
        };
        input.click();
      });
    }});
    await managed.runMain();
    const exports=await managed.getAssemblyExports('SoloUI.Website.dll');
    const host=exports.SoloUI.Website.BrowserHost;
    const error=host.Start(); if(error) throw new Error(error);
    // A persisted document owns its live windows and history until it is actually discarded.
    window.addEventListener('pagehide',event=>{if(!event.persisted)host.Shutdown();});
    started=true;
    window.soloUI={host,sources,slots};
    return host;
  })();
}
function inspectorFor(slot) {
 const composition=designerComposition(slot);
 let inspector=composition?.querySelector('[data-component=inspector]');
 if (!inspector) {
   inspector=document.createElement('div');
   inspector.className='live-slot article-inspector';
   Object.assign(inspector.dataset,{component:'inspector',width:330,height:170});
   inspector.innerHTML=`<div class="live-root" id="${slot.querySelector('.live-root').id}-inspector"></div>`;
   slot.after(inspector); fit(inspector); new ResizeObserver(()=>fit(inspector)).observe(inspector);
 }
 return inspector;
}
function wireWorkbench(host,element,container,inspector,slot) {
 const toggle=container.querySelector('.design-mode');
 const tools=container.querySelector('[data-component=toolbox]');
 const help=container.querySelector('.mode-help');
 const guide=help.textContent;
 const inspectorId=inspector.querySelector('.live-root').id;
 tools.dataset.state='ready';
 toggle.disabled=false;
 async function changeMode() {
   if(toggle.disabled)return;
   toggle.disabled=true;
   const enable=toggle.getAttribute('aria-checked')!=='true';
   try {
     if(enable) {
       // The phone layout removes both companion panes from layout. Mount needs their current dimensions.
       container.classList.remove('running');
       fit(tools);
       fit(inspector);
       const error=host.MountDesigner(element,inspectorId,true);
       if(error)throw new Error(error);
     } else if(!await host.LeaveDesigner(element)) {
       help.textContent='Finish the current property edit first.';
       return;
     }
     toggle.setAttribute('aria-checked',String(enable));
     for(const pane of [tools,inspector]) pane.parentElement.inert=!enable;
     for(const button of container.querySelectorAll('.designer-actions button')) {
       if (button.textContent==='Undo'||button.textContent==='Redo') button.disabled=!enable;
     }
     help.textContent=enable?guide:'Try the live controls. Turn Designer mode on to edit again.';
   } catch(error) { help.textContent=error.message; }
   finally {
     container.classList.toggle('running',toggle.getAttribute('aria-checked')!=='true');
     toggle.disabled=false;
   }
 }
 toggle.addEventListener('click',changeMode);
 window.addEventListener('keydown',event=>{
   if(event.key!=='F12'||event.ctrlKey||event.shiftKey||event.altKey||event.metaKey)return;
   const rect=slot.getBoundingClientRect();
   if(rect.bottom<0||rect.top>innerHeight)return;
   event.preventDefault();event.stopImmediatePropagation();
   if(!event.repeat) void changeMode();
 },true);
}
async function mount(slot) {
 if(slot.dataset.component==='inspector' || slot.dataset.state) return;
 const group=slot.dataset.workbench ? [...designerComposition(slot).querySelectorAll('.live-slot')] : [slot];
 for(const item of group) {
   item.dataset.state='loading';
   loading.add(item);
   progress(item,...(started?['Starting example…']:downloading()));
 }
 try {
  const host=await runtime();
  for(const item of group) progress(item,'Starting example…');
  // Yield between synchronous mounts so downloaded examples and pending input can be painted.
  await new Promise(resolve=>requestAnimationFrame(()=>setTimeout(resolve,0)));
  const {width,height,columns}=fit(slot), element=slot.querySelector('.live-root').id;
  let error;
  if(slot.dataset.component==='designer') {
   const inspector=inspectorFor(slot);
   const workbench=Boolean(slot.dataset.workbench);
   if(!workbench) {
     const toolbox=document.createElement('div');toolbox.id=element+'-toolbox';
     toolbox.setAttribute('aria-hidden','true');toolbox.inert=true;
     Object.assign(toolbox.style,{position:'fixed',left:'-10000px',width:'280px',height:'520px',visibility:'hidden'});
     document.body.append(toolbox);
   }
   error=host.MountDesigner(element,inspector.querySelector('.live-root').id,workbench);
   const configure=()=>host.ConfigureDesigner(element,matchMedia('(max-width:760px)').matches);
   if(!error&&!workbench){configure();matchMedia('(max-width:760px)').addEventListener('change',configure);}
   inspector.dataset.state=error?'failed':'ready';
   // History uses the session's normal document replay; it has no page-side state.
   const container=designerComposition(slot);
   if (workbench && !error) wireWorkbench(host,element,container,inspector,slot);
   const actions=container.querySelector('.designer-actions')??document.createElement('div'); actions.className='designer-actions';
   for(const [label,redo] of [['Undo',false],['Redo',true]]) {
     const button=document.createElement('button');button.type='button';button.textContent=label;
     button.onclick=()=>host.History(element,redo);actions.append(button);
   }
   const copy=document.createElement('button');copy.type='button';copy.textContent='Copy full C#';
   copy.onclick=async()=>{
     const source=host.Source(element);
     try {await navigator.clipboard.writeText(source);copy.textContent='Copied';}
     catch {
       const link=document.createElement('a');link.href=URL.createObjectURL(new Blob([source],{type:'text/plain;charset=utf-8'}));
       link.download=slot.dataset.sourceFile||'GridWindow.Designer.cs';link.click();setTimeout(()=>URL.revokeObjectURL(link.href),1000);
       copy.textContent='Downloaded C#';
     }
   };actions.append(copy);
   if (!workbench) inspector.parentElement.append(actions);
  } else if(slot.dataset.component==='components') {
   error=host.MountComponents(element,width,height,columns);
  } else error=host.Mount(slot.dataset.component,element,width);
  if(error) throw new Error(error);
  slot.dataset.state='ready';
 } catch(error) {
   for(const item of group) failed(item);
   console.error(slot.dataset.component,error);
 } finally {
   for(const item of group) loading.delete(item);
 }
}
const observer=new IntersectionObserver(entries=>{
 for(const entry of entries) if(entry.isIntersecting){observer.unobserve(entry.target);queueMicrotask(()=>mount(entry.target));}
},{rootMargin:'500px'});
for(const slot of slots) if(!['inspector','toolbox'].includes(slot.dataset.component)) observer.observe(slot);
