// An icon and accent color for each section in CategoryApi/taxonomy.json. Labels come from the API.
const SECTIONS: Record<string, { icon: string; accent: string }> = {
  clothing: { icon: '👕', accent: '#2f7bd8' },
  shoes: { icon: '👟', accent: '#6b5ca5' },
  accessories: { icon: '👜', accent: '#c2577a' },
  kitchen: { icon: '🍳', accent: '#d9822b' },
  decor: { icon: '🏺', accent: '#b0479c' },
  linens: { icon: '🛏️', accent: '#5a8fa8' },
  furniture: { icon: '🪑', accent: '#8b5e34' },
  media: { icon: '📚', accent: '#a0522d' },
  electronics: { icon: '🎧', accent: '#2a9d8f' },
  toys_baby: { icon: '🧸', accent: '#e0a526' },
  sporting_goods: { icon: '🏀', accent: '#d64545' },
  crafts_office: { icon: '✏️', accent: '#c9a227' },
  tools: { icon: '🔨', accent: '#607080' },
  seasonal: { icon: '🎄', accent: '#2e8b57' },
}

const FALLBACK = { icon: '📦', accent: '#9ca3af' }

// An unknown key gets a neutral style, so adding a section to the API doesn't break the UI.
export function sectionStyle(key: string) {
  return Object.hasOwn(SECTIONS, key) ? SECTIONS[key] : FALLBACK
}
