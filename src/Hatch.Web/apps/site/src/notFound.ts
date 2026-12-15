// The 404 page's one script: an address under demo/ is handed to the demo.
import { demoHandOff } from './demoHandOff'

const to = demoHandOff(location, import.meta.env.BASE_URL)
if (to) location.replace(to)
