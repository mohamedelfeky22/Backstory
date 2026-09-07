// Package resolve maps parsed frames onto real files in the project.
//
// Pipeline stage 3. Assigns every frame either a ResolvedPath or an
// UnresolvedReason, and derives IsUserCode from that outcome alone.
//
// Layer: Resolver tier.
package resolve
