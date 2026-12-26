import {B, clear, px, check} from '../common.js';
// Candidate for reload-live.html. This module is meant to fail after its sync read.
clear(B);check('candidate own canvas',px(),B);
throw Error('intentional load failure after readPixels');
