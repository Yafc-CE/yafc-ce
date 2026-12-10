using System;
using System.Collections.Generic;
using System.Linq;

namespace Yafc.Model;

/// <summary>
/// A group of production pages that are solved together, as one model. A page is in at most one group (<see cref="ProjectPage.groupGuid"/>), and a
/// group without pages is removed.
/// </summary>
public class PageGroup(Project project, Guid guid = default) : ModelObject<Project>(project) {
    public Guid guid { get; } = guid == default ? Guid.NewGuid() : guid;
    public string name { get; set; } = "";

    [SkipSerialization] public IEnumerable<ProjectPage> pages => owner.pages.Where(p => p.groupGuid == guid);
}
