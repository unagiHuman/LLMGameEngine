import {g, check} from '../common.js';
const F = g.FRAMEBUFFER, status = () => g.checkFramebufferStatus(F); check('canvas', status(), g.FRAMEBUFFER_COMPLETE); g.bindFramebuffer(F, g.createFramebuffer()); check('nothing attached', status(), g.FRAMEBUFFER_INCOMPLETE_MISSING_ATTACHMENT);
const t = g.createTexture(); g.bindTexture(g.TEXTURE_2D, t); g.framebufferTexture2D(F, g.COLOR_ATTACHMENT0, g.TEXTURE_2D, t, 0); check('a texture without an image', status(), g.FRAMEBUFFER_INCOMPLETE_ATTACHMENT);
g.texStorage2D(g.TEXTURE_2D, 1, g.RGBA8, 4, 4); check('with one', status(), g.FRAMEBUFFER_COMPLETE);
const r = g.createRenderbuffer(); g.bindRenderbuffer(g.RENDERBUFFER, r); g.renderbufferStorageMultisample(g.RENDERBUFFER, 4, g.DEPTH_COMPONENT16, 4, 4); g.framebufferRenderbuffer(F, g.DEPTH_ATTACHMENT, g.RENDERBUFFER, r); check('other samples', status(), g.FRAMEBUFFER_INCOMPLETE_MULTISAMPLE);
g.deleteRenderbuffer(r); check('deleted', status(), g.FRAMEBUFFER_COMPLETE); g.framebufferTexture2D(F, g.COLOR_ATTACHMENT0, g.TEXTURE_2D, null, 0); check('taken off', status(), g.FRAMEBUFFER_INCOMPLETE_MISSING_ATTACHMENT);
