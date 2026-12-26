import {g, G, check, px, target, program} from '../common.js';
const t = g.createTexture(), f = g.createFramebuffer(); g.bindTexture(g.TEXTURE_2D, t); g.texStorage2D(g.TEXTURE_2D, 1, g.RGBA32UI, 2, 2); g.texParameteri(g.TEXTURE_2D, g.TEXTURE_MIN_FILTER, g.NEAREST); g.texParameteri(g.TEXTURE_2D, g.TEXTURE_MAG_FILTER, g.NEAREST);
g.bindFramebuffer(g.FRAMEBUFFER, f); g.framebufferTexture2D(g.FRAMEBUFFER, g.COLOR_ATTACHMENT0, g.TEXTURE_2D, t, 0); g.viewport(0, 0, 2, 2);
g.useProgram(program('out highp uvec4 o;void main(){o=uvec4(7u,4000000000u,uint(gl_FragCoord.x),1u);}')); g.drawArrays(g.TRIANGLES, 0, 3);
target(2, 2); g.bindTexture(g.TEXTURE_2D, t); g.useProgram(program('uniform highp usampler2D s;out vec4 o;void main(){uvec4 v=texelFetch(s,ivec2(gl_FragCoord.xy),0);o=v==uvec4(7u,4000000000u,uint(gl_FragCoord.x),1u)?vec4(0,1,0,1):vec4(1,0,0,1);}')); g.drawArrays(g.TRIANGLES, 0, 3);
check('drawn and read by a shader', [px(0, 0), px(1, 1)], [G, G]);
