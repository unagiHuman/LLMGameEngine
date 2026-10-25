const bufferKey=Symbol('buffer'),opaqueKey=Symbol('opaque'),defaultSize=Symbol('default-size');
const maximumCachedBindings=64;
const object=value=>value!==null&&typeof value==='object'&&!Array.isArray(value);
const integer=value=>Number.isSafeInteger(value)&&value>=0;
const node=()=>({children:new Map(),record:null});

// Only ordinary data dictionaries are normalized. Accessors, extra descriptor
// fields and invalid numeric ranges go through native creation on every call.
function dictionary(value,allowed,required){
  if(!object(value))return null;
  const prototype=Object.getPrototypeOf(value);if(prototype!==Object.prototype&&prototype!==null)return null;
  const properties=Object.getOwnPropertyDescriptors(value),keys=Reflect.ownKeys(properties);
  if(keys.some(key=>typeof key!=='string'||!allowed.includes(key)||!Object.hasOwn(properties[key],'value'))
    ||required.some(key=>!Object.hasOwn(properties,key)))return null;
  return properties;
}
function bindingKeys(device,layout,entries){
  if(!object(device)||!object(layout)||!Array.isArray(entries)||entries.length>maximumCachedBindings)return null;
  const ordered=[];
  for(const entry of entries){
    const fields=dictionary(entry,['binding','resource'],['binding','resource']);if(!fields)return null;
    const binding=fields.binding.value,resource=fields.resource.value;
    if(!integer(binding)||binding>0xffffffff||!object(resource))return null;
    if('buffer' in resource){
      const values=dictionary(resource,['buffer','offset','size'],['buffer']);if(!values)return null;
      const buffer=values.buffer.value,offset=values.offset?.value??0,size=values.size?.value;
      // GPUBuffer.size is immutable. Unknown mock/wrapper ranges are uncached.
      let bytes;try{bytes=buffer?.size;}catch{return null;}
      if(!object(buffer)||!integer(bytes)||!integer(offset)||offset%4!==0||offset>=bytes
        ||values.offset&&values.offset.value!==undefined&&(!integer(values.offset.value))
        ||size!==undefined&&(!integer(size)||size===0||size%4!==0||size>bytes-offset)
        ||size===undefined&&(bytes-offset)%4!==0)return null;
      ordered.push({binding,tokens:[binding,bufferKey,buffer,offset,size===undefined?defaultSize:size]});
    }else{
      // Samplers and texture views are opaque identity objects. Plain dictionaries
      // are not assumed to be valid GPU objects; native validation handles them.
      const prototype=Object.getPrototypeOf(resource);
      if(prototype===Object.prototype||prototype===null||Object.hasOwn(resource,'offset')||Object.hasOwn(resource,'size'))return null;
      ordered.push({binding,tokens:[binding,opaqueKey,resource]});
    }
  }
  ordered.sort((a,b)=>a.binding-b.binding);
  if(ordered.some((entry,index)=>index>0&&entry.binding===ordered[index-1].binding))return null;
  const keys=[device,layout];for(const entry of ordered)keys.push(...entry.tokens);return keys;
}

/** Owner-local preparation only: resource contents and numeric guards remain live.
 * GPU asynchronous creation validity cannot be established here. Keep existing
 * error scopes and failed-owner rejection/reset; this cache is not a validation
 * receipt. Malformed descriptors never reuse an earlier cached group.
 */
export class FramePreparationCache{
  #enabled;#maxBindGroups;#maxTextureViews;#disposed=false;#root=node();#nodes=1;
  #groupSize=0;#groupHead=null;#groupTail=null;#views=new Map();#viewHead=null;#viewTail=null;
  #layouts=new WeakMap();#stats={bindGroupRequests:0,bindGroupHits:0,bindGroupMisses:0,bindGroupBypassed:0,bindGroupCreates:0,bindGroupEvictions:0,
    textureViewRequests:0,textureViewHits:0,textureViewMisses:0,textureViewBypassed:0,textureViewCreates:0,textureViewEvictions:0,
    layoutRequests:0,layoutHits:0,layoutMisses:0,layoutBypassed:0,layoutCreates:0,resets:0,disposals:0};
  constructor({enabled=true,maxBindGroups=1024,maxTextureViews=256}={}){
    if(typeof enabled!=='boolean'||!integer(maxBindGroups)||!integer(maxTextureViews))throw new TypeError('WEBGPU_FRAME_PREPARATION_SETTINGS');
    this.#enabled=enabled;this.#maxBindGroups=maxBindGroups;this.#maxTextureViews=maxTextureViews;
  }
  get enabled(){return this.#enabled;}
  #open(){if(this.#disposed)throw new Error('WEBGPU_FRAME_PREPARATION_DISPOSED');}
  layout(pipeline,index=0){
    this.#open();this.#stats.layoutRequests++;
    if(!this.#enabled||!object(pipeline)||!integer(index)||index>3){this.#stats.layoutBypassed++;this.#stats.layoutCreates++;return pipeline.getBindGroupLayout(index);}
    let layouts=this.#layouts.get(pipeline);
    if(layouts?.has(index)){this.#stats.layoutHits++;return layouts.get(index);}
    this.#stats.layoutMisses++;this.#stats.layoutCreates++;const layout=pipeline.getBindGroupLayout(index);
    if(!layouts){layouts=new Map();this.#layouts.set(pipeline,layouts);}layouts.set(index,layout);return layout;
  }
  #createGroup(device,layout,entries,label){
    this.#stats.bindGroupCreates++;return device.createBindGroup({layout,entries,...(label===undefined?{}:{label})});
  }
  #unlinkGroup(record){
    if(record.previous)record.previous.next=record.next;else this.#groupHead=record.next;
    if(record.next)record.next.previous=record.previous;else this.#groupTail=record.previous;
    record.previous=null;record.next=null;
  }
  #touchGroup(record){
    if(this.#groupTail===record)return;
    this.#unlinkGroup(record);record.previous=this.#groupTail;
    if(this.#groupTail)this.#groupTail.next=record;else this.#groupHead=record;this.#groupTail=record;
  }
  #evictGroup(){
    const record=this.#groupHead;this.#unlinkGroup(record);record.leaf.record=null;this.#groupSize--;this.#stats.bindGroupEvictions++;
    for(let i=record.path.length-1;i>=0;i--){const step=record.path[i];if(step.child.record||step.child.children.size)break;step.parent.children.delete(step.key);this.#nodes--;}
  }
  bindGroup(device,layout,entries,label){
    this.#open();this.#stats.bindGroupRequests++;
    let keys=null;
    // Exotic dictionary introspection must not add a rejection that native
    // descriptor conversion would not produce (for example a Proxy ownKeys trap).
    if(this.#enabled&&this.#maxBindGroups)try{keys=bindingKeys(device,layout,entries);}catch{}
    if(!keys){this.#stats.bindGroupBypassed++;return this.#createGroup(device,layout,entries,label);}
    let leaf=this.#root;for(const key of keys){leaf=leaf.children.get(key);if(!leaf)break;}
    if(leaf?.record){this.#stats.bindGroupHits++;this.#touchGroup(leaf.record);return leaf.record.group;}
    this.#stats.bindGroupMisses++;const group=this.#createGroup(device,layout,entries,label),path=[];leaf=this.#root;
    for(const key of keys){let child=leaf.children.get(key);if(!child){child=node();leaf.children.set(key,child);this.#nodes++;}path.push({parent:leaf,key,child});leaf=child;}
    const record={group,leaf,path,previous:this.#groupTail,next:null};leaf.record=record;
    if(this.#groupTail)this.#groupTail.next=record;else this.#groupHead=record;this.#groupTail=record;this.#groupSize++;
    if(this.#groupSize>this.#maxBindGroups)this.#evictGroup();return group;
  }
  #unlinkView(record){
    if(record.previous)record.previous.next=record.next;else this.#viewHead=record.next;
    if(record.next)record.next.previous=record.previous;else this.#viewTail=record.previous;
    record.previous=null;record.next=null;
  }
  #touchView(record){
    if(this.#viewTail===record)return;
    this.#unlinkView(record);record.previous=this.#viewTail;
    if(this.#viewTail)this.#viewTail.next=record;else this.#viewHead=record;this.#viewTail=record;
  }
  textureView(texture,descriptor){
    this.#open();this.#stats.textureViewRequests++;
    if(!this.#enabled||!this.#maxTextureViews||descriptor!==undefined||!object(texture)){
      this.#stats.textureViewBypassed++;this.#stats.textureViewCreates++;return descriptor===undefined?texture.createView():texture.createView(descriptor);
    }
    const cached=this.#views.get(texture);
    if(cached){this.#stats.textureViewHits++;this.#touchView(cached);return cached.view;}
    this.#stats.textureViewMisses++;this.#stats.textureViewCreates++;const view=texture.createView();
    const record={texture,view,previous:this.#viewTail,next:null};this.#views.set(texture,record);
    if(this.#viewTail)this.#viewTail.next=record;else this.#viewHead=record;this.#viewTail=record;
    if(this.#views.size>this.#maxTextureViews){const old=this.#viewHead;this.#unlinkView(old);this.#views.delete(old.texture);this.#stats.textureViewEvictions++;}
    return view;
  }
  #clear(){
    this.#root=node();this.#nodes=1;this.#groupSize=0;this.#groupHead=null;this.#groupTail=null;
    this.#views.clear();this.#viewHead=null;this.#viewTail=null;this.#layouts=new WeakMap();
  }
  reset(){this.#open();this.#clear();this.#stats.resets++;}
  dispose(){if(this.#disposed)return;this.#clear();this.#disposed=true;this.#stats.disposals++;}
  inspect(){return {enabled:this.#enabled,disposed:this.#disposed,maxBindGroups:this.#maxBindGroups,maxTextureViews:this.#maxTextureViews,
    bindGroups:this.#groupSize,textureViews:this.#views.size,trieNodes:this.#nodes,
    maxTrieNodes:1+this.#maxBindGroups*(2+5*maximumCachedBindings),...this.#stats};}
}
