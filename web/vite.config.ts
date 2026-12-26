import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

export default defineConfig({
  plugins: [react()],
  server: { port: 5173, strictPort: true, proxy: { '/api': 'http://localhost:5080' } },
  // ASP.NET Core serves the built files, so the application has one origin.
  build: { outDir: '../src/Clinic.Web/wwwroot', emptyOutDir: true },
});
