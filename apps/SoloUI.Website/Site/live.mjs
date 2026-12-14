import {changedDeclarations} from './generated-source.mjs';
const slots = [...document.querySelectorAll('.live-slot')];
const sources = new Map();
const initialStatements = new Map();
const pendingHighlights = new WeakMap();
let runtimePromise;
const designerComposition = slot => slot.closest('.edit-composition,.article-specimen,.designer-workbench');
function connectInspector(slot) {
  const composition=slot.closest('.edit-composition'),svg=composition?.querySelector('.edit-connect');
  if(!svg || !window.soloUI)return;
  if(matchMedia('(min-width:761px)').matches) {
    const windowHeight=composition.querySelector('.window-proof').getBoundingClientRect().height;
    const sourceHeight=composition.querySelector('.hero-source').getBoundingClientRect().height;
    // Longer authored statements need their own space below the live window.
    composition.style.setProperty('--proof-min-height',Math.max(455,Math.ceil(windowHeight+20+sourceHeight))+'px');
  }
  const id=slot.querySelector('.live-root').id;
  const field=JSON.parse(soloUI.host.Inspect(id,true)).find(c=>c.Name==='PropertyColumns');
  const packageItem=JSON.parse(soloUI.host.Inspect(id,false)).find(c=>c.Kind==='GroupBox'&&c.Text==='Package');
  const inspector=composition.querySelector('[data-component=inspector]');
  svg.style.visibility=field?'':'hidden';
  if(!field||!packageItem||!inspector)return;
  const bounds=composition.getBoundingClientRect(),a=inspector.getBoundingClientRect(),b=slot.getBoundingClientRect(),code=composition.querySelector('.hero-source').getBoundingClientRect();
  const point=(rect,control,width)=>({x:rect.x-bounds.x+(control.X+control.Width)*rect.width/width,y:rect.y-bounds.y+(control.Y+control.Height/2)*rect.width/width});
  const from=point(a,field,Number(inspector.dataset.width)),to=point(b,packageItem,Number(slot.dataset.width));
  to.x=b.x-bounds.x+packageItem.X*b.width/Number(slot.dataset.width);
  const bend=(a.right+b.left)/2-bounds.x;
  svg.setAttribute('viewBox',`0 0 ${bounds.width} ${bounds.height}`);
  svg.querySelector('path').setAttribute('d',`M ${from.x} ${from.y} H ${bend} V ${to.y} H ${to.x-5} M ${to.x-5} ${to.y} H ${bend} V ${code.y-bounds.y+code.height-8} H ${code.x-bounds.x-5}`);
}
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
  const height = Number(phone && slot.dataset.phoneHeight || slot.dataset.height);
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
async function showCSharp(target, text) {
  if (!target) return;
  if (target.textContent===text && (target.childElementCount || pendingHighlights.has(target))) return;
  target.textContent=text;
  const revision=Symbol();
  pendingHighlights.set(target,revision);
  try {
    const {highlight}=await import('/syntax.js');
    if(pendingHighlights.get(target)===revision) target.innerHTML=highlight(text,'csharp');
  } catch(error) {console.error('Code highlighting',error);}
  finally {if(pendingHighlights.get(target)===revision) pendingHighlights.delete(target);}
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
    void showCSharp(composition.querySelector('.workbench-changes code'),changes);
    void showCSharp(target,slot.dataset.workbench ? source : changes);
    requestAnimationFrame(()=>requestAnimationFrame(()=>connectInspector(slot)));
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
    const managed=await dotnet.create();
    const {attachSoloUI}=await import('/runtime/soloui-browser.js');
    await attachSoloUI(managed);
    managed.setModuleImports('soloui-website',{sourceChanged, helpAddress:()=>new URL('/docs/',location.href).href, chooseImage() {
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
    const exports=await managed.getAssemblyExports('SoloUI.Website.dll');
    const host=exports.SoloUI.Website.BrowserHost;
    await managed.runMain();
    const error=host.Start(); if(error) throw new Error(error);
    // A persisted document owns its live windows and history until it is actually discarded.
    window.addEventListener('pagehide',event=>{if(!event.persisted)host.Shutdown();});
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
async function mount(slot) {
 if(slot.dataset.component==='inspector' || slot.dataset.state) return;
 slot.dataset.state='loading';
 try {
  const host=await runtime();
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
   const compositionRoot=slot.closest('.edit-composition');
   if(!error&&compositionRoot){
     const connect=()=>requestAnimationFrame(()=>requestAnimationFrame(()=>connectInspector(slot)));
     new ResizeObserver(connect).observe(compositionRoot);
     for(const event of ['pointerup','keyup'])compositionRoot.addEventListener(event,connect);
   }
   inspector.dataset.state=error?'failed':'ready';
   // History uses the session's normal document replay; it has no page-side state.
   const container=designerComposition(slot);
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
   error=host.MountComponents(element,width,height,slot.dataset.catalogGeometry,columns);
  } else error=host.Mount(slot.dataset.component,element,width);
  if(error) throw new Error(error);
  slot.dataset.state='ready';
 } catch(error) {
   slot.dataset.state='failed';slot.querySelector('.live-status').textContent=error.message;
   console.error(slot.dataset.component,error);
 }
}
const observer=new IntersectionObserver(entries=>{
 for(const entry of entries) if(entry.isIntersecting){observer.unobserve(entry.target);queueMicrotask(()=>mount(entry.target));}
},{rootMargin:'500px'});
for(const slot of slots) if(!['inspector','toolbox'].includes(slot.dataset.component)) observer.observe(slot);
