// Node test equivalent of build.mjs's generated decoder module.
import {register} from 'node:module';
register('./shell-resolver.mjs',import.meta.url);
