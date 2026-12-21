// Same append hook in the HTTP response and Node's ESM loader.
export function bind(name, source) {
  const field = {'school.js': 'ROCK_TOPS', 'world.js': 'grid'}[name]
  return field ? source + '\nexport { ' + field + ' };\n' : source
}
