package render

import (
	"sort"
	"strings"

	"github.com/mohamedelfeky22/Backstory/internal/model"
)

// frameworkPrefixes are namespaces that are almost never the developer's code.
//
// Display grouping only. This heuristic may never override a successful
// resolution: if a frame resolved to a file inside the project it is user
// code, whatever its namespace says. A company package that happens to start
// with one of these would otherwise be wrongly suppressed.
var frameworkPrefixes = []string{
	"System.", "Microsoft.", "Internal.", "Newtonsoft.",
	"Serilog.", "AutoMapper.", "MediatR.", "Polly.",
	"NUnit.", "Xunit.", "MSTest.", "Moq.",
}

// namespaceOf returns a coarse grouping label for an unresolved frame.
func namespaceOf(symbol string) string {
	for _, prefix := range frameworkPrefixes {
		if strings.HasPrefix(symbol, prefix) {
			return strings.TrimSuffix(prefix, ".") + ".*"
		}
	}

	// Fall back to the first two dotted segments, which is usually the
	// package or assembly a frame came from.
	parts := strings.Split(symbol, ".")
	switch {
	case len(parts) >= 2:
		return parts[0] + "." + parts[1] + ".*"
	case len(parts) == 1 && parts[0] != "":
		return parts[0]
	default:
		return "(unknown)"
	}
}

// groupUnresolved counts unresolved frames by reason, and within the
// not_in_project reason, by namespace.
//
// Every unresolved frame lands in exactly one bucket. The renderer asserts
// that these counts plus the resolved count equal the total, so a frame cannot
// go missing without the output saying so.
func groupUnresolved(frames []model.Frame) ([]reasonGroup, int) {
	counts := map[model.UnresolvedReason]int{}
	namespaces := map[model.UnresolvedReason]map[string]int{}
	total := 0

	for i := range frames {
		f := &frames[i]
		if f.Resolved() || f.UnresolvedReason == nil {
			continue
		}

		reason := *f.UnresolvedReason
		counts[reason]++
		total++

		if namespaces[reason] == nil {
			namespaces[reason] = map[string]int{}
		}
		namespaces[reason][namespaceOf(f.RawSymbol)]++
	}

	groups := make([]reasonGroup, 0, len(counts))
	for reason, n := range counts {
		groups = append(groups, reasonGroup{
			Reason:  reason,
			Count:   n,
			Example: topNamespaces(namespaces[reason], 3),
		})
	}

	// Sorted by count then name so output is deterministic regardless of map
	// iteration order (FR-026).
	sort.Slice(groups, func(i, j int) bool {
		if groups[i].Count != groups[j].Count {
			return groups[i].Count > groups[j].Count
		}
		return groups[i].Reason < groups[j].Reason
	})

	return groups, total
}

// reasonGroup is a count of unresolved frames sharing one reason.
type reasonGroup struct {
	Reason  model.UnresolvedReason
	Count   int
	Example string
}

// topNamespaces renders the most common namespaces in a bucket.
func topNamespaces(counts map[string]int, limit int) string {
	if len(counts) == 0 {
		return ""
	}

	type entry struct {
		name string
		n    int
	}
	entries := make([]entry, 0, len(counts))
	for name, n := range counts {
		entries = append(entries, entry{name, n})
	}
	sort.Slice(entries, func(i, j int) bool {
		if entries[i].n != entries[j].n {
			return entries[i].n > entries[j].n
		}
		return entries[i].name < entries[j].name
	})

	if len(entries) > limit {
		entries = entries[:limit]
	}

	names := make([]string, len(entries))
	for i, e := range entries {
		names[i] = e.name
	}
	return strings.Join(names, ", ")
}

// reasonLabel gives a human phrasing for a wire reason value.
func reasonLabel(r model.UnresolvedReason) string {
	switch r {
	case model.ReasonNoFileInfo:
		return "no file info"
	case model.ReasonAmbiguous:
		return "ambiguous"
	case model.ReasonNotInProject:
		return "not in project"
	case model.ReasonFileUnreadable:
		return "file unreadable"
	default:
		return string(r)
	}
}
