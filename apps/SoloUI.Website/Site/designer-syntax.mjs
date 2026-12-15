import {createHighlight} from './syntax.mjs';

// The initial source is already colored in the HTML. Only edited C# reaches this worker.
const highlight = await createHighlight();
self.onmessage = ({data:{id,text}}) => self.postMessage({id,html:highlight(text)});
