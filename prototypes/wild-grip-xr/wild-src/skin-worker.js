// The game sends a compiled module and its own shared arena once. The workers
// never see the managed heap or modify the live simulation.
let mailbox, query;
function receive({data}) {
  if (!mailbox) {
    mailbox = new Int32Array(data.memory.buffer, data.lane * 64, 1);
    try {
      const {exports} = new WebAssembly.Instance(data.module, {env:{memory:data.memory}});
      exports.__stack_pointer.value = (data.lane + 1) * 65536;
      query = exports.skin_contacts;
      Atomics.store(mailbox, 0, 1);
    } catch { Atomics.store(mailbox, 0, -2); }
  } else {
    let result = -2;
    try {
      const count = query(...data);
      result = count < 0 ? -1 : count + 1;
    } finally {
      Atomics.store(mailbox, 0, result);
      Atomics.notify(mailbox, 0);
    }
  }
}
self.onmessage = event => {
  const peer=event.data.peer;
  if(peer){
    // All later jobs come straight from the game worker. Its synchronous
    // wait reads the mailbox, never a queued reply on the page thread.
    peer.onmessage=receive;
    peer.addEventListener('close',()=>self.close?.());
  } else receive(event);
  self.postMessage(0); // Complete the page's Worker load accounting.
};
