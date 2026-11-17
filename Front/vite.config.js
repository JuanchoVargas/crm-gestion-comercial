import { defineConfig } from "vite";
import path from 'path';
import fs from 'fs';
import { fileURLToPath } from 'url';
import vue from "@vitejs/plugin-vue";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const resolve = (dir) => path.join(__dirname, dir);
export default defineConfig({
	plugins: [
		vue({
			script: { defineModel: true, propsDestructure: true },
			reactivityTransform: false,
		}),
	],
	test: {
		globals: true,
		environment: 'jsdom', // Simula el DOM para componentes Vue
		include: ['tests/**/*.spec.ts'], // Permite ambas ubicaciones
	},
	base: "/",
	server: {
		port: 3000,
	},
	resolve: {
		alias: {
			"@": resolve("src"),
			"devextreme/ui": "devextreme/esm/ui",
		},
	},
	build: {
		// El build SIEMPRE sale a Front/dist. dist/ es territorio exclusivo de Vite
		// (por eso emptyOutDir puede ser true sin riesgo); copiarlo al sitio publicado
		// es tarea del despliegue, nunca de un comando de npm.
		emptyOutDir: true,
		outDir: "dist",
		rollupOptions: {
			treeshake: false,
			// Do not mark 'vue' as external in production builds — bundle the Vue runtime
			// so the final build files can run in browsers without additional import maps.
		},
	},
	// ...existing code...
});
