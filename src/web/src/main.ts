import '@fontsource-variable/inter'
import '@fontsource/space-grotesk/600.css'
import '@fontsource/space-grotesk/700.css'
import { createPinia } from 'pinia'
import { createApp } from 'vue'
import App from './App.vue'
import { createAppRouter } from './app/router'
import { useThemeStore } from './app/theme'
import { installRandomUuidPolyfill } from './shared/randomUuidPolyfill'
import './style.css'

// Must run before any request is built: command ids use crypto.randomUUID(), missing over plain HTTP.
installRandomUuidPolyfill()

const app = createApp(App)
const pinia = createPinia()
app.use(pinia)
app.use(createAppRouter())

// Creating the store starts it following the ui.theme setting and the system preference.
useThemeStore()

app.mount('#app')
