/** Who came late was there. The minutes stand in their own column, and the day itself is not marked. */
export const calm = (s: string) => s.replace(/^Lt(?=-|$)/, 'P').replace(/^LE(?=-|$)/, 'EE')
