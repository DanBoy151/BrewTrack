import '@fontsource-variable/inter'
import '@fontsource/space-grotesk/600.css'
import '@fontsource/space-grotesk/700.css'
import { createPinia } from 'pinia'
import { createApp } from 'vue'
import App from './App.vue'
import { createAppRouter } from './app/router'
import { useThemeStore } from './app/theme'
import './style.css'

const app = createApp(App)
const pinia = createPinia()
app.use(pinia)
app.use(createAppRouter())

// Creating the store starts it following the ui.theme setting and the system preference.
useThemeStore()

app.mount('#app')
