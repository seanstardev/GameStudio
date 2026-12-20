import library from './vendor/fracturedjsonjs-5.1.0.mjs';
import {RecordError} from './record-values.mjs';

const {Formatter, NumberListAlignment, EolStyle, CommentPolicy} = library;

// Inspect the original spelling so
// duplicate properties count too, without recursing on very deep source.
function beyondFormatterDepth(text) {
  let depth = 0;
  let quoted = false;
  for (let i = 0; i < text.length; i++) {
    const c = text[i];
    if (quoted) {
      if (c === '\\') i++;
      else if (c === '"') quoted = false;
    } else if (c === ']' || c === '}') {
      depth--;
    } else if (depth > 64 && !/\s/.test(c)) {
      return true;
    } else if (c === '"') quoted = true;
    else if (c === '[' || c === '{') depth++;
  }
  return false;
}

export function formatDataSource(text) {
  if (typeof text !== 'string') throw new RecordError('invalid-source');
  try {
    JSON.parse(text);
    if (beyondFormatterDepth(text)) return text;

    const formatter = new Formatter();
    Object.assign(formatter.Options, {
      MaxTotalLineLength: 160, IndentSpaces: 0,
      SimpleBracketPadding: false, NestedBracketPadding: false,
      ColonPadding: false, CommaPadding: false, CommentPadding: false,
      MaxPropNamePadding: 0, ColonBeforePropNamePadding: false,
      MaxTableRowComplexity: -1, MaxInlineComplexity: 8,
      MaxCompactArrayComplexity: 1, AllowTableSegments: false,
      CollapseOpeningBrackets: true, CollapseClosingBrackets: true,
      MinCompactArrayRowItems: 1, NumberListAlignment: NumberListAlignment.Left,
      PreserveBlankLines: false, AllowTrailingCommas: false,
      CommentPolicy: CommentPolicy.TreatAsError, JsonEolStyle: EolStyle.Lf
    });
    return formatter.Reformat(text, 0).replace(/[\r\n]+$/, '') + '\n';
  } catch {
    throw new RecordError('invalid-source');
  }
}
