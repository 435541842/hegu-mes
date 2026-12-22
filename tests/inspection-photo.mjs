import { readFileSync } from 'node:fs'
export const photo = readFileSync(new URL('./fixtures/inspection.jpg',import.meta.url)).toString('base64')
