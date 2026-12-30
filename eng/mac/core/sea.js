// Replaces the ground of the stock page. Look through the centre at the waves.
import {Ocean} from 'engine/ocean';
box.position.set(-1.7, 0.3, 0);
const sea = new Ocean({wind: 4, color: '#00b8c8', mirror: false});
scene.add(sea);
sea.update(0);
