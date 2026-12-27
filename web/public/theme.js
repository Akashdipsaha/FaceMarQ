// set the theme before the first paint, so the page never flashes
try {
  var t = localStorage.getItem('fm-theme')
  var dark = t === 'dark' || ((!t || t === 'auto') && matchMedia('(prefers-color-scheme: dark)').matches)
  document.documentElement.dataset.theme = dark ? 'dark' : 'light'
} catch (e) {}
