/** @type {import('tailwindcss').Config} */
export default {
  content: ['./index.html', './src/**/*.{ts,tsx}'],
  theme: {
    extend: {
      colors: {
        cnc: {
          bg: '#0b0f17',
          panel: '#111827',
          card: '#1a2234',
          border: '#263248',
          accent: '#06b6d4',
          amber: '#f59e0b',
          emerald: '#10b981',
          danger: '#ef4444'
        }
      }
    }
  },
  plugins: []
}
