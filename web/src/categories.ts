// Keys match the options in CategoryApi/JevClassifier.cs.
const CATEGORIES: Record<string, { label: string; icon: string; accent: string }> = {
  clothing: { label: 'Clothing', icon: '👕', accent: '#2f7bd8' },
  books: { label: 'Books', icon: '📚', accent: '#a0522d' },
  kitchen: { label: 'Kitchen', icon: '🍳', accent: '#d9822b' },
  decor: { label: 'Decor', icon: '🏺', accent: '#b0479c' },
  art_office: { label: 'Art & office', icon: '✏️', accent: '#c9a227' },
  electronics: { label: 'Electronics', icon: '🎧', accent: '#2a9d8f' },
  sporting_goods: { label: 'Sporting goods', icon: '🏀', accent: '#d64545' },
}

const FALLBACK = { icon: '📦', accent: '#9ca3af' }

// An unknown key falls back to the raw key, so adding a category to the API doesn't break the UI.
export function categoryInfo(key: string) {
  return Object.hasOwn(CATEGORIES, key) ? CATEGORIES[key] : { label: key, ...FALLBACK }
}
