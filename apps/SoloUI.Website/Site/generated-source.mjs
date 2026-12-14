// Fragments and dependencies come from the same writer that emits the full downloadable file.
export function changedDeclarations(initial, current, anchor) {
  const before=new Map(initial.map(statement=>[statement.Key,statement]));
  const now=new Map(current.map(statement=>[statement.Key,statement]));
  const selected=new Set(current.filter(statement=>before.get(statement.Key)?.Text!==statement.Text).map(statement=>statement.Key));
  const changedResources=new Set([...selected].filter(key=>key.startsWith('resource:')));
  for(const statement of current) {
    if(statement.Resources.some(name=>changedResources.has('resource:'+name)))selected.add(statement.Key);
  }
  if(now.has(anchor))selected.add(anchor);
  const queue=[...selected];
  for(let i=0;i<queue.length;i++) {
    for(const name of now.get(queue[i])?.Resources??[]) {
      const key='resource:'+name;
      if(now.has(key)&&!selected.has(key)){selected.add(key);queue.push(key);}
    }
  }
  const fragments=current.filter(statement=>selected.has(statement.Key)).map(statement=>statement.Text.trimEnd());
  for(const statement of initial) {
    if(!now.has(statement.Key)) {
      const lines=statement.Text.trimEnd().split(/\r?\n/);
      fragments.push(lines.map((line,index)=>line.match(/^\s*/)[0]+'// '+(index===0?'Removed declaration: ':'')+line.trimStart()).join('\n'));
    }
  }
  const lines=fragments.join('\n').split(/\r?\n/);
  const nonempty=lines.filter(line=>line.trim());
  const indent=nonempty.length?Math.min(...nonempty.map(line=>line.match(/^\s*/)[0].length)):0;
  return lines.map(line=>line.slice(indent)).join('\n');
}
