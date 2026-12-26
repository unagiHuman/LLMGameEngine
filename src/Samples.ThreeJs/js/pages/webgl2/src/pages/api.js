import {g, R, G, clear, px, check} from '../common.js';
const required=['copyTexSubImage2D','copyTexSubImage3D','createQuery','beginQuery','endQuery',
 'transformFeedbackVaryings','createTransformFeedback','bindTransformFeedback','createSampler','bindSampler'];
const missing=required.filter(k=>typeof g[k]!=='function');
check('missing methods',missing,[]);clear(missing.length?R:G);check('surface',px(),G);
if(!missing.length) {
  const q=g.createQuery();
  g.beginQuery(g.ANY_SAMPLES_PASSED,q);g.endQuery(g.ANY_SAMPLES_PASSED);
  const p=g.createProgram();g.transformFeedbackVaryings(p,['value'],g.SEPARATE_ATTRIBS);
  const tf=g.createTransformFeedback();g.bindTransformFeedback(g.TRANSFORM_FEEDBACK,tf);
  check('query and transform feedback objects',!!q && !!tf,true);
}
