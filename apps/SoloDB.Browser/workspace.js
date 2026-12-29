// Push initial paging into SoloDB. Execute arbitrary JavaScript callbacks in order, stopping the reader on Take or Any.
class Query {
  constructor(name, receiver, offset = 0, limit = -1, pipeline = [], raw = false, source = 'rows') {
    Object.assign(this, {name, receiver, offset, limit, pipeline, raw, source});
  }
  step(make) {
    return new Query(this.name, this.receiver, this.offset, this.limit, [...this.pipeline, make], this.raw, this.source);
  }
  visit(consume) {
    if (this.limit === 0) return;
    const accept = this.pipeline.reduceRight((next, make) => make(next), consume);
    if (typeof this.source === 'function') return this.source(accept);
    const origin = !this.raw && (this.source === 'rows' || this.source === 'compiled') ? this.name : null;
    __visit(this.name, this.receiver, this.offset, this.limit, (text, id) => {
      const value = __parse(text, origin, this.receiver);
      if (!origin && !this.raw && value.Item && typeof value.Item === 'object') {
        origins.set(value.Item, this.name);
        attachReferences(value.Item, this.name, this.receiver);
      }
      return accept(value, BigInt(id));
    }, this.raw, this.source);
  }
  OrderBy(selector) { return this.ordered([[selector, 1]]); }
  OrderByDescending(selector) { return this.ordered([[selector, -1]]); }
  ordered(keys) {
    // A JavaScript key selector may inspect any field. Evaluate it once per item, preserving ties.
    const ordered = new Query(this.name, this.receiver, 0, -1, [next => next], this.raw, accept => {
      const entries = this.ToArray().map(item => ({item, values: keys.map(([key]) => key(item))}));
      entries.sort((a,b) => {
        for (let i = 0; i < keys.length; i++) {
          const x = a.values[i], y = b.values[i];
          if (x === y || x == null && y == null) continue;
          if (x == null || x < y) return -keys[i][1];
          if (y == null || x > y) return keys[i][1];
        }
        return 0;
      });
      for (const entry of entries) if (!accept(entry.item)) break;
    });
    ordered.ThenBy = key => this.ordered([...keys, [key, 1]]);
    ordered.ThenByDescending = key => this.ordered([...keys, [key, -1]]);
    return ordered;
  }
  Where(test) { return this.step(next => item => !test(item) || next(item)); }
  Select(map) { return this.step(next => item => next(map(item))); }
  Skip(count) {
    const n = Math.max(0, count);
    if (!this.pipeline.length)
      return new Query(this.name, this.receiver, this.offset + n, this.limit < 0 ? -1 : Math.max(0, this.limit - n), [], this.raw, this.source);
    return this.step(next => {
      let left = n;
      return item => left-- > 0 || next(item);
    });
  }
  Take(count) {
    const n = Math.max(0, count);
    if (!this.pipeline.length || n === 0)
      return new Query(this.name, this.receiver, this.offset, this.limit < 0 ? n : Math.min(n, this.limit), [], this.raw, this.source);
    return this.step(next => {
      let left = n;
      return item => next(item) && --left > 0;
    });
  }
  Count(test) {
    let n = 0;
    this.visit(item => { if (!test || test(item)) n++; return true; });
    return n;
  }
  Any(test) { return (test ? this.Where(test) : this).Take(1).Count() > 0; }
  First(test) {
    const items = (test ? this.Where(test) : this).Take(1).ToArray();
    if (!items.length) throw new Error('No matching element.');
    return items[0];
  }
  FirstOrDefault(test) { return (test ? this.Where(test) : this).Take(1).ToArray()[0] ?? null; }
  ToArray() {
    const rows = [];
    this.visit(item => { rows.push(item); return true; });
    return rows;
  }
}

// JavaScript arithmetic still uses number. Retain the original token on the owning
// object or array so editing a different field never rounds a stored fraction.
const numberTokens = new WeakMap();
// Keep the read contract enumerable for object spread. On writes omit members
// that were synthesized for an older document and still have their read value.
const defaultsHandle = Symbol('SoloDB absent members');
function renameKeys(value, escape, writing = false) {
  const renamed = {};
  const originals = tokensOf(value);
  const tokens = new Map();
  for (const [key, item] of Object.entries(value)) {
    if (writing && isDefault(value,key,item)) continue;
    const name = escape ? (key.startsWith('$') ? '$' + key : key) : (key.startsWith('$$') ? key.slice(1) : key);
    Object.defineProperty(renamed, name, {value: item, enumerable: true, configurable: true, writable: true});
    if (originals?.has(key)) tokens.set(name, originals.get(key));
  }
  if (tokens.size) numberTokens.set(renamed, tokens);
  return renamed;
}
function originalNumber(holder, key, value) {
  const token = tokensOf(holder)?.get(key);
  return token !== undefined && Object.is(value, Number(token)) ? token : undefined;
}
function exposeDefault(row, field, value) {
  row[defaultsHandle][field] = value;
  Object.defineProperty(row, field, {
    configurable:true, enumerable:true, get() { return value; },
    set(next) {
      // A direct assignment may explicitly store even the CLR default.
      // Leave any prior spread copies with their own snapshot of absent fields.
      const remaining = {...this[defaultsHandle]};
      delete remaining[field];
      this[defaultsHandle] = remaining;
      Object.defineProperty(this, field, {value:next, writable:true, configurable:true, enumerable:true});
    }
  });
}
function isDefault(holder, key, value) {
  const defaults = holder?.[defaultsHandle];
  return defaults && Object.hasOwn(defaults, key) && Object.is(defaults[key], value);
}
function encode(key, value) {
  if (isDefault(this, key, value)) return undefined;
  if (typeof value === 'bigint') return { $__bigint: String(value) };
  if (typeof value === 'number') {
    const token = originalNumber(this, key, value);
    if (token !== undefined) return { $__number: token };
    if (!Number.isFinite(value)) throw new RangeError('Non-finite numbers cannot be stored in JSON.');
  }
  if (value && typeof value === 'object' && !Array.isArray(value) && Object.keys(value).some(k => k.startsWith('$')))
    return renameKeys(value, true, true);
  return value;
}
// A number can share its binary approximation with another stored token. Move the
// tokens by position for structural operations, never by matching rounded values.
function trackedArray(items) {
  const tokens = numberTokens.get(items);
  if (!tokens) return items;
  const proxy = new Proxy(items, {
    set(target, key, next) {
      const changed = Reflect.set(target, key, next);
      if (!changed) return false;
      tokens.delete(key);
      if (key === 'length') for (const index of tokens.keys()) if (+index >= next) tokens.delete(index);
      return true;
    },
    deleteProperty(target, key) {
      tokens.delete(key);
      return Reflect.deleteProperty(target, key);
    },
    get(target, key, receiver) {
      if (typeof key !== 'string' || !arrayMoves.has(key) || target[key] !== Array.prototype[key])
        return Reflect.get(target, key, receiver);
      return function(...args) {
        if (this !== proxy) return Array.prototype[key].apply(this, args);
        const entries = target.map((value,i) => ({value, token:tokens.get(String(i))}));
        const result = key === 'filter'
          ? entries.filter((entry,i) => args[0].call(args[1],entry.value,i,proxy))
          : moveEntries(key, entries, args);
        if (!key.startsWith('to') && key !== 'slice' && key !== 'with' && key !== 'filter') {
          tokens.clear();
          target.length = entries.length;
          for (let i=0; i<entries.length; i++) {
            if (i in entries) target[i] = entries[i].value;
            else delete target[i];
            if (entries[i]?.token !== undefined) tokens.set(String(i),entries[i].token);
          }
        }
        if (result === entries) return proxy;
        if (!Array.isArray(result)) return typeof result === 'number' ? result : result?.value;
        const values = result.map(entry => entry.value);
        const kept = new Map();
        result.forEach((entry,i) => { if (entry?.token !== undefined) kept.set(String(i),entry.token); });
        if (kept.size) numberTokens.set(values, kept);
        return trackedArray(values);
      };
    }
  });
  numberTokens.set(proxy, tokens);
  return proxy;
}
const arrayMoves = new Set(['reverse','sort','splice','shift','unshift','pop','push','slice','copyWithin','fill',
  'toReversed','toSorted','toSpliced','with','filter']);
function moveEntries(key, entries, args) {
  const wrap = value => ({value});
  if (key === 'splice' || key === 'toSpliced') args = [...args.slice(0,2), ...args.slice(2).map(wrap)];
  if (key === 'unshift' || key === 'push') args = args.map(wrap);
  if (key === 'fill') args[0] = wrap(args[0]);
  if (key === 'with') args[1] = wrap(args[1]);
  if (key === 'sort' || key === 'toSorted') {
    const compare = args[0];
    args[0] = (a,b) => compare ? compare(a.value,b.value) :
      String(a.value) < String(b.value) ? -1 : String(a.value) > String(b.value) ? 1 : 0;
  }
  return Array.prototype[key].apply(entries,args);
}
const origins = new WeakMap();
// An enumerable symbol survives object spread and Object.assign, but is never
// a JSON field. The opaque handle points at the row, independently of its Id field.
const rowHandle = Symbol('SoloDB row');
const physicalRows = new WeakMap();
function rowOrigin(item) {
  return physicalRows.get(item?.[rowHandle]);
}
function attachRow(item, identity) {
  const handle = {};
  if (Reflect.defineProperty(item, rowHandle, {value:handle, configurable:true, enumerable:true})) {
    physicalRows.set(handle, identity);
    const tokens = numberTokens.get(item);
    if (tokens) numberTokens.set(handle,tokens);
  }
}
function tokensOf(value) {
  return numberTokens.get(value) ?? numberTokens.get(value?.[rowHandle]);
}
function __parse(text, name, receiver = 0) {
  const parsed = JSON.parse(text, function(key, value) {
    if (Array.isArray(value)) return trackedArray(value);
    if (!value || typeof value !== 'object') return value;
    const keys = Object.keys(value);
    if (keys.length === 1 && keys[0] === '$__bigint') return BigInt(value.$__bigint);
    if (keys.length === 1 && keys[0] === '$__number') {
      if (!numberTokens.has(this)) numberTokens.set(this, new Map());
      numberTokens.get(this).set(key, value.$__number);
      return Number(value.$__number);
    }
    const identity = value.$__row;
    if (identity) delete value.$__row;
    const defaults = value.$__defaults;
    if (defaults) delete value.$__defaults;
    const result = keys.some(k => k.startsWith('$$')) ? renameKeys(value, false) : value;
    if (identity) attachRow(result, identity);
    if (defaults) {
      result[defaultsHandle] = defaults;
      for (const [field, initial] of Object.entries(defaults)) exposeDefault(result,field,initial);
    }
    return result;
  });
  if (name && parsed && typeof parsed === "object") {
    origins.set(parsed, name);
    attachReferences(parsed, name, receiver);
  }
  return parsed;
}

const SoloDBEventsResult = Object.freeze({EventHandled: 'EventHandled', RemoveHandler: 'RemoveHandler'});
const SearchQuery = Object.fromEntries(
  ['AllWords','Phrase','Prefix','TypeAhead','LiteralChunks','Fts5Syntax'].map(Kind => [Kind, Text => ({Kind, Text})]));

const __contracts = new Map();
const __storedIds = new Set();
const refDetails = new WeakMap();
class DBRef {
  constructor(id, load, key, value) {
    this.Id = id;
    refDetails.set(this, {load, key, value});
  }
  get HasValue() { return this.Id !== 0n || refDetails.get(this).typed !== undefined; }
  get IsLoaded() { return refDetails.get(this).value !== undefined; }
  get Value() {
    const info = refDetails.get(this);
    if (!this.HasValue) return null;
    if (info.value === undefined) {
      if (!info.load) throw new Error('This reference has no collection context.');
      info.value = info.load(this.Id);
    }
    return info.value;
  }
  get HasTypedId() { const info = refDetails.get(this); return info.typed !== undefined || !!info.key && this.HasValue; }
  get TypedId() {
    const info = refDetails.get(this);
    if (!this.HasTypedId) throw new Error('No typed key is available.');
    return info.typed ?? this.Value[info.key];
  }
  static get None() { return new this(0n); }
  static To(key) {
    if (key == null) throw new TypeError('Supply an identifier or use None.');
    if (this !== DBRef) return new this(physicalId(key));
    // A bigint may be a custom key. Only the receiving field can resolve it.
    const ref = new this(0n);
    refDetails.get(ref).typed = key;
    return ref;
  }
  static From(item) {
    const id = rowOrigin(item)?.[1] ?? item.Id;
    return new this(typeof id === 'string' && !rowOrigin(item) ? 0n : BigInt(id ?? 0), null, null, item);
  }
}
class FileRef extends DBRef {}
class DirectoryRef extends DBRef {}
class DBRefMany {
  constructor(load = null) {
    this.load = load;
    this.entries = [];
    this.original = [];
    this.WasCleared = this.HasPendingMutations = false;
    return new Proxy(this, {
      get: (target, key, receiver) => typeof key === 'string' && /^(0|[1-9][0-9]*)$/.test(key)
        ? target.Item(Number(key)) : Reflect.get(target,key,receiver)
    });
  }
  get items() {
    if (this.load) {
      this.entries = this.load();
      this.load = null;
      this.accept();
    }
    return this.entries;
  }
  // Serializing an owner must never recursively load the relationship graph.
  toJSON() { return {IsLoaded:this.IsLoaded, HasPendingMutations:this.HasPendingMutations}; }
  accept() {
    this.original = this.items.map(item => String(identityOf(item)));
    this.WasCleared = this.HasPendingMutations = false;
  }
  get Count() { return this.items.length; }
  get IsLoaded() { return !this.load; }
  [Symbol.iterator]() { return this.items[Symbol.iterator](); }
  Item(i) { return this.items[i]; }
  Add(item) { this.items.push(item); this.HasPendingMutations = true; }
  Insert(i,item) { this.items.splice(i,0,item); this.HasPendingMutations = true; }
  IndexOf(item) { return this.items.findIndex(value => identityOf(value) === identityOf(item)); }
  Contains(item) { return this.IndexOf(item) >= 0; }
  Remove(item) { const i = this.IndexOf(item); if (i < 0) return false; this.RemoveAt(i); return true; }
  RemoveAt(i) { this.items.splice(i,1); this.HasPendingMutations = true; }
  Clear() { this.items.length = 0; this.WasCleared = this.HasPendingMutations = true; }
}
class FileRefMany extends DBRefMany {}
class DirectoryRefMany extends DBRefMany {}
function identityOf(item) {
  const identity = rowOrigin(item);
  return identity ? BigInt(identity[1]) : item?.Id;
}
function physicalId(key) {
  if (typeof key !== 'bigint' || key <= 0n) throw new TypeError('Expected a positive physical row Id.');
  return key;
}

function referenceBinding(receiver, name, field, spec) {
  const call = (op,id) => __reference(receiver,name,field,op,String(id));
  const load = id => __parse(call('load',id), spec.file ? null : spec.target, receiver);
  const Type = spec.file === 'DirectoryId' ? DirectoryRef : spec.file ? FileRef : DBRef;
  const make = id => new Type(BigInt(id ?? 0), load, spec.key);
  return {call,load,make};
}

function attachReferences(row, name, receiver) {
  const fields = __contracts.get(name);
  if (!fields) return;
  for (const [field, spec] of Object.entries(fields)) {
    const {call,load,make} = referenceBinding(receiver,name,field,spec);
    if (!spec.many) {
      const ref = make(row[field]);
      if (row[defaultsHandle] && Object.hasOwn(row[defaultsHandle],field)) exposeDefault(row,field,ref);
      else row[field] = ref;
      continue;
    }
    const owner = identityOf(row);
    const List = spec.file === 'DirectoryId' ? DirectoryRefMany : spec.file ? FileRefMany : DBRefMany;
    row[field] = new List(() => {
      const ids = owner ? JSON.parse(call('many',owner)) : [];
      return ids.map(spec.file ? make : load);
    });
  }
}

function encodeReference(collection, row, field, spec, item, changed) {
  const info = refDetails.get(item);
  if (info.load) return item.Id || null;
  const {call,make} = referenceBinding(collection.receiver,collection.name,field,spec);
  const key = info.typed ?? (item.Id || !spec.key ? undefined : info.value?.[spec.key]);
  let id = item.Id;
  if (key != null) id = spec.key ? BigInt(call('key',JSON.stringify(key,encode))) : physicalId(key);
  if (!id && info.value) throw new Error('Insert the related document before linking it.');
  // Publish the resolved reference only when the write succeeds. A single factory
  // value can be used in two slots whose contracts resolve it to different rows.
  if (id) changed.push(() => {
    const slot = Object.getOwnPropertyDescriptor(row,field);
    if (slot?.writable && slot.value === item) row[field] = make(id);
  });
  return id || null;
}

function encodeRows(collection, method, args, changed) {
  const fields = __contracts.get(collection.name);
  if (!fields || !Object.keys(fields).length) return JSON.stringify(args, encode);
  const rows = new Set(method.endsWith('Batch') ? args[0] : [args[0]]);
  return JSON.stringify(args, function(key, value) {
    if (rows.has(value) && value && typeof value === 'object') {
      const copy = renameKeys(value, true, true);
      for (const [field, spec] of Object.entries(fields)) {
        const item = copy[field];
        if (spec.many) {
          if (item !== undefined && !(item instanceof DBRefMany)) throw new TypeError('Expected a reference list for ' + field);
          if (item && (item.HasPendingMutations || method.startsWith('Insert'))) {
            const ids = item.items.map(target => {
              const id = identityOf(target);
              if (!id) throw new Error('Insert the related document before linking it.');
              return String(id);
            });
            copy[field] = {$__links:[item.original,ids]};
            changed.push(() => item.accept());
          } else delete copy[field];
        } else if (item instanceof DBRef) {
          copy[field] = encodeReference(collection,value,field,spec,item,changed);
        }
      }
      return copy;
    }
    if (value?.$__links && fields[key]?.many) return value;
    return encode.call(this,key,value);
  });
}
class Collection extends Query {
  constructor(name, receiver, raw) {
    super(name, receiver, 0, -1, [], raw);
  }
  get Name() { return this.name; }
  get InTransaction() { return this.call('InTransaction'); }
  get IncludeType() { return this.call('IncludeType'); }
  call(method, ...args) {
    if (method === 'Delete' || method === 'TryGetById' || method === 'GetById') {
      if (args[0] instanceof DBRef) args[0] = {TypedId:args[0].TypedId};
      else if (this.raw && typeof args[0] === 'bigint') args[0] = {RowId:args[0]};
    }
    const identity = rowOrigin(args[0]);
    if (method === 'Update' && identity?.[0] === this.name) {
      if (args.length === 1) args.push(BigInt(identity[1]));
      args.push(!!identity[2]);
    }
    if (method.startsWith('InsertOrReplace')) {
      const rows = method.endsWith('Batch') ? args[0] : [args[0]];
      args.push(rows.map(row => {
        const source = rowOrigin(row);
        return source?.[0] === this.name ? [BigInt(source[1]), !!source[2]] : null;
      }));
    }
    const changed = [];
    const write = method === 'Update' || method.startsWith('Insert');
    const payload = write && !this.raw ? encodeRows(this, method, args, changed) : JSON.stringify(args, encode);
    const text = __collection(this.name, method, payload, this.receiver, this.raw);
    for (const accept of changed) accept();
    if (method === 'Insert' || method === 'InsertOrReplace') {
      const id = BigInt(text);
      assignId(args[0], id, this.name);
      return id;
    }
    if (method === 'InsertBatch' || method === 'InsertOrReplaceBatch') {
      const ids = __parse(text).map(BigInt);
      ids.forEach((id, i) => assignId(args[0][i], id, this.name));
      return ids;
    }
    return __parse(text, !this.raw && (method === 'GetById' || method === 'TryGetById') ? this.name : null, this.receiver);
  }
  Count(test) { return test ? super.Count(test) : this.call('Count'); }
  Search(text) { return this.SearchIn(null, text); }
  SearchIn(index, text) {
    return new Query(this.name, this.receiver, 0, -1, [], this.raw, JSON.stringify([index, text]));
  }
  Compile(build) {
    const query = new Query(this.name, this.receiver, 0, -1, [], this.raw, 'compiled');
    return (...args) => build(query, ...args);
  }
  Unregister(handler) { __unregister(this.name, handler); }
}
for (const method of __bindings.Collection) {
  Collection.prototype[method] = function(...args) { return this.call(method, ...args); };
}
for (const event of __bindings.Event) {
  Collection.prototype[event] = function(handler) { __register(this.name, event, handler, this.receiver, this.raw); };
}
for (const method of __bindings.Selector) {
  Collection.prototype[method] = function(select) {
    const path = Symbol('path');
    const member = parts => new Proxy({}, {get: (_, key) => key === path ? parts : member([...parts,key])});
    const fields = select(member([]))?.[path];
    if (!fields?.length || !fields.every(field => typeof field === 'string')) throw new Error('Select a stored field.');
    return this.call(method, ...fields);
  };
}
for (const method of __bindings.Mutation) {
  Collection.prototype[method] = function(filter, ...args) {
    return __mutation(tx => {
      const collection = this.raw ? tx.GetUntypedCollection(this.name) : tx.GetCollection(this.name);
      // A scalar has no Id member. Carry the physical row independently of the value exposed to the predicate.
      const rows = [];
      collection.visit((item, id) => {
        if (!filter(item)) return true;
        rows.push({item, id});
        return !method.endsWith('One');
      });
      for (const {item, id} of rows) {
        if (method.startsWith('Delete')) collection.Delete({RowId:id});
        else if (method.startsWith('Replace')) collection.call('Update', args[0], id);
        else {
          for (const transform of args) transform(item);
          collection.call('Update', item, id);
        }
      }
      return rows.length;
    }, this.receiver);
  };
}
const __collectionProxy = (name, receiver = 0, raw = false) => new Collection(name, receiver, raw);
const __collectionNames = contextId => JSON.parse(__names(contextId));
const __databaseProxy = (contextId = 0) => {
  const target = {
    get ConnectionString() { return __connectionString(contextId); },
    get FileSystem() { return __fileSystemProxy(contextId); },
    ListCollectionNames: () => __collectionNames(contextId),
    WithTransaction: callback => __transaction(callback, contextId),
    WithTransactionAsync: callback => __transactionAsync(callback, contextId),
    ...Object.fromEntries(__bindings.Database.map(method => [method, (name = '') => __database(contextId, method, name)])),
    GetCollection: name => __collectionProxy(__database(contextId,'GetCollection',name),contextId),
    GetUntypedCollection: name => __collectionProxy(__database(contextId,'GetCollection',name),contextId,true)
  };
  return new Proxy(target, {
    get(target, member) {
      if (member in target) return Reflect.get(target, member);
      if (!(member in Collection.prototype) || !target.CollectionExists('db')) return undefined;
      const proxy = __collectionProxy('db', contextId);
      const value = proxy[member];
      return typeof value === 'function' ? value.bind(proxy) : value;
    }
  });
};
const __fileSystemProxy = contextId => new Proxy(Object.create(null), {
  get(_target, member) {
    if (!__bindings.Files.includes(member)) return undefined;
    return (...args) => {
      const method = String(member);
      const encoded = JSON.stringify(args, (_key, value) => {
        if (typeof value === 'bigint') return { $__bigint: String(value) };
        if (value instanceof Uint8Array) return { $__bytes: Array.from(value) };
        return value;
      });
      const result = __filesystem(method, encoded, contextId);
      if (method === 'ReadAt') return __decodeBase64(__parse(result));
      return __parse(result);
    };
  }
});
const __decodeBase64 = text => {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/';
  const bytes = [];
  let buffer = 0, bits = 0;
  for (const character of text) {
    if (character === '=') break;
    const digit = alphabet.indexOf(character);
    if (digit < 0) continue;
    buffer = (buffer << 6) | digit;
    bits += 6;
    if (bits >= 8) { bits -= 8; bytes.push((buffer >> bits) & 255); }
  }
  return Uint8Array.from(bytes);
};
globalThis.db = __databaseProxy();
function format(value) {
  if (typeof value === 'string') return value;
  if (typeof value === 'bigint') return String(value) + 'n';
  try {
    return JSON.stringify(value, function(key, item) {
      if (typeof item === 'bigint') return String(item) + 'n';
      const token = typeof item === 'number' ? originalNumber(this, key, item) : undefined;
      return token === undefined ? item : JSON.rawJSON(token);
    }) ?? String(value);
  } catch {
    return '[unserializable value]';
  }
}
function log(...args) {
  const text = args.map(format).join(' ');
  let inspect = '';
  if (args.some(item => item && typeof item === 'object')) {
    try {
      const names = new Set();
      const values = JSON.stringify(args, function(key, value) {
        const origin = origins.get(value);
        if (!origin || Array.isArray(value)) return encode.call(this, key, value);
        names.add(origin);
        // The replacer visits fields on this copy. Carry their number tokens with the escaped keys.
        const row = renameKeys(value, true);
        row.$__origin = origin;
        return row;
      });
      inspect = '[' + JSON.stringify([...names]) + ',' + values + ']';
    } catch { /* Cyclic objects still have a printable fallback. */ }
  }
  __log(text, inspect);
}
globalThis.console = new Proxy({ log }, {
  get(target, member) {
    if (member in target) return Reflect.get(target, member);
    if (!(member in Collection.prototype) || !db.CollectionExists('console')) return undefined;
    const proxy = __collectionProxy('console');
    const value = proxy[member];
    return typeof value === 'function' ? value.bind(proxy) : value;
  }
});
function assignId(item, id, name) {
  if (!item || typeof item !== 'object' || Array.isArray(item)) return;
  const stored = __storedIds.has(name) || !!rowOrigin(item)?.[2];
  attachRow(item, [name, String(id), stored]);
  if (!stored && (item.Id == null || item.Id === 0n)) Reflect.set(item, 'Id', id);
}
