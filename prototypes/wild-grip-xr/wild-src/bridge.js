// The page methods called by imports.js. Only this adapter knows the byte
// addresses and record layouts sent by ForwardWindowPresenter in Engine.cs.
export class MeatPage {
  album                                                                        ;
  store                       ;
  sound                       ;
  stopped                           ;
  first             ;
  lost             ;
  back             ;
  renew             ;
  resume             ;
  gone = false;
  times             = [];
  sent = 0;
  drawn = 0;
  heard = 0;
  pictures = 0;
           stats              ;

                   items               = [];
                   runs               = [];

  constructor(canvas                   , renderer              ) {this.canvas=canvas;this.renderer=renderer;}  program(name        , glsl        , lit        , lamps        ) {
    this.renderer.program(name, glsl, !!lit, !!lamps);
  }

  material(id        , line        , clear        ) {
    const [name, ...pairs] = line.split(' ');
    const images = pairs.map((pair)                   => {
      const [key, value] = pair.split('=');
      return [key, Number(value)];
    });
    this.renderer.material(id, { name, images, clear: !!clear });
  }

  texture(id        , w        , h        , rgba            , srgb        , mips        , repeat        ) {
    this.renderer.texture(id, w, h, rgba, !!srgb, !!mips, !!repeat);
  }

  text(id        , text        , size        , w        , h        , middle        , weight        ) {
    this.renderer.text(id, text, size, w, h, !!middle, weight);
  }

  freeTexture(id        ) { this.renderer.freeTexture(id); }
  freeMesh(slot        ) { this.renderer.freeMesh(slot); }

  fur(heap, slot, poses, faces, guides, density) {
    const {buffer,byteOffset} = heap;
    // Eight vec4s per moving triangle, four per static hair guide.
    const vertices = new Float32Array(buffer,byteOffset+poses,faces*32);
    const colors = guides ? new Float32Array(buffer,byteOffset+guides,faces*density*16) : undefined;
    this.renderer.mesh(slot,{vertices,colors,density,tinted:true});
    this.sent += vertices.byteLength + (colors?.byteLength ?? 0);
  }

  mesh(heap            , slot        , vertices        , count        ,
       indices        , many        , colors        , tinted        , recolor = 0 ) {
    const { buffer, byteOffset } = heap;
    const upload = {
      // Reuse the existing vertex buffer only after the presenter verified
      // its bytes and the destination explicitly advertised delta support.
      vertices: recolor && this.renderer.colorOnly ? undefined : new Float32Array(buffer, byteOffset + vertices, count * 8),
      indices: indices ? new Uint32Array(buffer, byteOffset + indices, many) : undefined,
      colors: colors ? new Float32Array(buffer, byteOffset + colors, count * 4) : undefined,
      tinted: !!tinted,
    };
    const start = this.stats && performance.now();
    this.renderer.mesh(slot, upload);
    if (this.stats) this.stats.drawMs += performance.now() - start ;
    this.sent += (upload.vertices?.byteLength ?? 0) + (upload.indices?.byteLength ?? 0) + (upload.colors?.byteLength ?? 0);
  }

  draw(_heap            , ints            , floats              , view        ,
       items        , many        , lamps        , lit        , corners        ,
       points        , runs        , count        ) {
    // Reuse numeric records, never the heap views. Matrices stay in place
    // so we don't need a new array or a 64-byte copy per instance.
    const start = items >>> 2, stride = 20;
    for (let n = 0, at = start; n < many; n++, at += stride) {
      const item = this.items[n] ??= { slot: 0, material: 0, count: 0, shadow: false, worldOffset: n * stride + 4 };
      item.slot = ints[at];
      item.material = ints[at + 1];
      item.count = ints[at + 2];
      item.shadow = !!ints[at + 3];
    }
    this.items.length = many;
    for (let n = 0, at = runs >>> 2; n < count; n++, at += 3) {
      const run = this.runs[n] ??= { image: 0, first: 0, count: 0 };
      run.image = ints[at];
      run.first = ints[at + 1];
      run.count = ints[at + 2];
    }
    this.runs.length = count;
    const camera = floats.subarray(view >>> 2, (view >>> 2) + 56);
    const begin = this.stats && performance.now();
    if (this.renderer.draw({
      view: camera.slice(), night: !!camera[39],
      lights: floats.subarray(lamps >>> 2, (lamps >>> 2) + lit * 8).slice(),
      items: this.items, transforms: floats.subarray(start, start + many * stride).slice(),
      corners: floats.subarray(corners >>> 2, (corners >>> 2) + points * 8).slice(),
      runs: this.runs,
    })) {
      this.drawn = many;
      this.pictures++;
      if (this.stats) this.stats.drawMs += performance.now() - begin ;
    }
  }

  read(rgba            ) {
    const pixels = this.renderer.pixels(false), row = 1920 * 4;
    for (let y = 0; y < 1080; y++) {
      rgba.set(pixels.subarray((1079 - y) * row, (1080 - y) * row), y * row);
    }
  }

  photo(text        ) { this.album.take(this.renderer.pixels(true), text); }
}
