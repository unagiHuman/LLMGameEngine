// A translating rigid part with a breakable parent joint. Coordinates are in
// metres, time in seconds. Geometry handles are borrowed, never cloned here.
// The caller owns the collision/gesture test and supplies a topology revision.
const vec = v => v?.length === 3 && Number.isFinite(v[0]) && Number.isFinite(v[1]) && Number.isFinite(v[2])
const zero = [0, 0, 0]

export class DetachableBody {
  #state = 'attached'
  #hand = null
  #revision
  #socket
  #grip = new Float64Array(3)
  #mass
  #parts

  constructor({revision, center, mass, radius = 0, parts}) {
    if (revision == null || !vec(center) || !Number.isFinite(mass) || mass <= 0 ||
        !Number.isFinite(radius) || radius < 0 || parts?.parent == null ||
        parts.child == null || parts.child === parts.parent) throw TypeError('Invalid rigid part')
    this.#revision = revision
    this.#socket = Array.from(center)
    this.#parts = Object.freeze({...parts})
    this.#mass = mass
    this.radius = radius
    this.position = new Float64Array(center)
    this.velocity = new Float64Array(3)
  }

  get state() { return this.#state }
  get detached() { return this.#state !== 'attached' }
  get parts() { return this.#parts }
  get revision() { return this.#revision }
  get owner() { return this.#hand }
  get mass() { return this.#mass }

  // A closed joint follows the parent. Keep the original rest point as the
  // reference for meshes authored in world coordinates.
  follow(displacement, velocity = zero) {
    if (this.detached || !vec(displacement) || !vec(velocity)) return false
    for (let i = 0; i < 3; ++i) this.position[i] = this.#socket[i] + displacement[i]
    this.velocity.set(velocity)
    return true
  }

  // Atomic transfer from parent to hand. A stale or duplicate cut is inert.
  // 'anchor' is the hand at acquisition, 'target' the current hand position.
  detach(revision, hand = null, anchor, target = anchor) {
    if (this.detached || revision !== this.#revision ||
        (hand != null && (!vec(anchor) || !vec(target)))) return false
    this.#state = 'free'
    if (hand == null) return true
    return this.grab(hand, anchor) && this.move(hand, target)
  }

  grab(hand, anchor) {
    if (this.#state !== 'free' || hand == null || !vec(anchor)) return false
    this.#hand = hand
    this.#state = 'held'
    for (let i = 0; i < 3; ++i) this.#grip[i] = this.position[i] - anchor[i]
    this.velocity.fill(0)
    return true
  }

  move(hand, target, dt = 0) {
    if (this.#state !== 'held' || hand !== this.#hand || !vec(target) || !Number.isFinite(dt) || dt < 0) return false
    for (let i = 0; i < 3; ++i) {
      const x = target[i] + this.#grip[i]
      this.velocity[i] = dt > 0 ? (x - this.position[i]) / dt : 0
      this.position[i] = x
    }
    return true
  }

  release(hand, velocity = this.velocity) {
    if (this.#state !== 'held' || hand !== this.#hand || !vec(velocity)) return false
    this.#state = 'free'
    this.#hand = null
    this.velocity.set(velocity)
    return true
  }

  impulse(j) {
    if (this.#state !== 'free' || !vec(j)) return false
    for (let i = 0; i < 3; ++i) this.velocity[i] += j[i] / this.#mass
    return true
  }

  // Free translation with constant acceleration and an optional support plane.
  step(dt, acceleration, floor = -Infinity) {
    if (this.#state !== 'free' || !Number.isFinite(dt) || dt <= 0 || !vec(acceleration) ||
        !(floor === -Infinity || Number.isFinite(floor))) return false
    for (let i = 0; i < 3; ++i) {
      this.position[i] += (this.velocity[i] + .5 * acceleration[i] * dt) * dt
      this.velocity[i] += acceleration[i] * dt
    }
    if (this.position[1] < floor + this.radius) {
      this.position[1] = floor + this.radius
      this.velocity[1] = Math.max(0, this.velocity[1])
    }
    return true
  }

  // Offset for a cached draw or a collider, with no allocation on the XR loop.
  offset(out) {
    for (let i = 0; i < 3; ++i) out[i] = this.position[i] - this.#socket[i]
    return out
  }
}
