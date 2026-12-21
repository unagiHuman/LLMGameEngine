import {registerHooks} from 'node:module'
import {readFileSync} from 'node:fs'
import {bind} from '../bindings.mjs'
const src = new URL('../game/src/', import.meta.url).href
const three = new URL('../three/r174/build/three.module.js', import.meta.url).href
registerHooks({
  resolve(name, context, next) {
    return name === 'three' ? {url: three, shortCircuit: true} : next(name, context)
  },
  load(url, context, next) {
    if (!url.startsWith(src)) return next(url, context)
    const name = url.slice(src.length)
    if (!['school.js', 'world.js', 'util.js'].includes(name)) throw Error(name)
    return {format: 'module', source: bind(name, readFileSync(new URL(url), 'utf8')), shortCircuit: true}
  }
})
export const school = await import('../game/src/school.js')
export const world = await import('../game/src/world.js')
export const THREE = await import('three')
