import {g, R, G, K, clear, px, check, target, program} from '../common.js';
// A 4-pixel square centred at (2,2). WebGL point coordinates start at the top left.
target();clear(K);
program('out vec4 o;void main(){o=gl_PointCoord.y<.5?vec4(0,1,0,1):vec4(1,0,0,1);}',
        'void main(){gl_Position=vec4(0,0,0,1);gl_PointSize=4.;}');
g.drawArrays(g.POINTS,0,1);
check('bottom,top',[px(1,0),px(1,3)],[R,G]);
