import { createApp } from 'vue'
import App from './App.vue'
import { registerShell } from './offlineShell'
import './style.css'
import './workspace.css'
createApp(App).mount('#app')
if (import.meta.env.PROD) void registerShell()
