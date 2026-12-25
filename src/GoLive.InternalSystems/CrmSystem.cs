using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GoLive.InternalSystems;

public sealed record CrmUser(Guid Id, string FullName, string Email, string Phone, string Title);

public sealed class CrmContact
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Mobile { get; set; } = "";
    public string GovernmentId { get; set; } = "";
    public string Segment { get; set; } = "Private";
    public Guid OwnerId { get; set; }
    public DateTime CreatedOn { get; set; }
}

public sealed class CrmCase
{
    public Guid Id { get; set; }
    public string TicketNumber { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public Guid CustomerId { get; set; }
    public string? Reply { get; set; }
    public bool Resolved { get; set; }
    public DateTime CreatedOn { get; set; }
}

public sealed record CrmSnapshot(List<CrmContact> Contacts, List<CrmCase> Cases);

/// <summary>
/// A stand-in for Dynamics 365. It follows the Dataverse Web API: OData paths, <c>$select</c>, <c>$expand</c>,
/// a small part of <c>$filter</c>, and PATCH that creates the row when it does not exist (upsert).
/// </summary>
public sealed partial class CrmSystem(Systems systems)
{
    private const string Root = "/api/data/v9.2";
    private readonly Lock _gate = new();
    private readonly List<CrmUser> _users = CrmSeed.Users();
    private List<CrmContact> _contacts = CrmSeed.Contacts(systems.Now);
    private List<CrmCase> _cases = [];
    private int _nextCase = 1041;

    public IReadOnlyList<CrmContact> Contacts { get { lock (_gate) return [.. _contacts]; } }
    public IReadOnlyList<CrmCase> Cases { get { lock (_gate) return [.. _cases]; } }
    public IReadOnlyList<CrmUser> Users => _users;

    /// <summary>What a private banker does in the CRM screen.</summary>
    public CrmCase? ReplyToCase(Guid id, string reply, bool resolve)
    {
        CrmCase? found;
        lock (_gate)
        {
            found = _cases.Find(c => c.Id == id);
            if (found is null) return null;
            found.Reply = reply;
            found.Resolved = resolve;
        }
        systems.Raise("crm", $"Case {found.TicketNumber} answered", found.Title);
        return found;
    }

    internal static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet(Root + "/contacts({id:guid})", (Guid id, HttpContext http) => Env(http).Crm.GetContact(id, http));
        app.MapGet(Root + "/contacts", (HttpContext http) => Env(http).Crm.ListContacts(http));
        app.MapPost(Root + "/contacts", (JsonObject body, HttpContext http) => Env(http).Crm.UpsertContact(Guid.NewGuid(), body, http));
        app.MapPatch(Root + "/contacts({id:guid})", (Guid id, JsonObject body, HttpContext http) => Env(http).Crm.UpsertContact(id, body, http));
        app.MapGet(Root + "/systemusers({id:guid})", (Guid id, HttpContext http) => Env(http).Crm.GetUser(id, http));
        app.MapGet(Root + "/incidents", (HttpContext http) => Env(http).Crm.ListCases(http));
        app.MapGet(Root + "/incidents({id:guid})", (Guid id, HttpContext http) => Env(http).Crm.GetCase(id, http));
        app.MapPost(Root + "/incidents", (JsonObject body, HttpContext http) => Env(http).Crm.UpsertCase(Guid.NewGuid(), body, http));
        app.MapPatch(Root + "/incidents({id:guid})", (Guid id, JsonObject body, HttpContext http) => Env(http).Crm.UpsertCase(id, body, http));
    }

    private static Systems Env(HttpContext http) => SystemsHost.Current(http);

    // ---- contacts ----

    private IResult GetContact(Guid id, HttpContext http)
    {
        CrmContact? contact;
        lock (_gate) contact = _contacts.Find(c => c.Id == id);
        return contact is null ? NotFound("contact", id) : Json(Shape(ToJson(contact), http.Request.Query, expandOwner: contact.OwnerId));
    }

    private IResult ListContacts(HttpContext http)
    {
        List<CrmContact> all;
        lock (_gate) all = [.. _contacts];
        return List(all.Select(c => (ToJson(c), (Guid?)c.OwnerId)), http.Request.Query);
    }

    private IResult UpsertContact(Guid id, JsonObject body, HttpContext http)
    {
        CrmContact contact;
        bool created;
        lock (_gate)
        {
            var existing = _contacts.Find(c => c.Id == id);
            created = existing is null;
            contact = existing ?? new CrmContact { Id = id, OwnerId = CrmSeed.Thandi, CreatedOn = systems.Now };
            var full = Text(body, "fullname") ?? string.Join(' ', new[] { Text(body, "firstname"), Text(body, "lastname") }.Where(x => !string.IsNullOrWhiteSpace(x)));
            if (!string.IsNullOrWhiteSpace(full)) contact.FullName = full;
            contact.Email = Text(body, "emailaddress1") ?? contact.Email;
            contact.Mobile = Text(body, "mobilephone") ?? contact.Mobile;
            contact.GovernmentId = Text(body, "governmentid") ?? contact.GovernmentId;
            contact.Segment = Text(body, "kpb_segment") ?? contact.Segment;
            if (created && contact.FullName.Length == 0) return Bad("A contact needs 'fullname', or 'firstname' and 'lastname'.");
            if (created) _contacts.Add(contact);
        }
        systems.Raise("crm", created ? "New contact" : "Contact updated", contact.FullName);
        return Written(http, "contacts", id);
    }

    private IResult GetUser(Guid id, HttpContext http)
    {
        var user = _users.Find(u => u.Id == id);
        return user is null ? NotFound("systemuser", id) : Json(Shape(ToJson(user), http.Request.Query, null));
    }

    // ---- incidents (cases) ----

    private IResult ListCases(HttpContext http)
    {
        List<CrmCase> all;
        lock (_gate) all = [.. _cases.OrderByDescending(c => c.CreatedOn)];
        return List(all.Select(c => (ToJson(c), (Guid?)null)), http.Request.Query);
    }

    private IResult GetCase(Guid id, HttpContext http)
    {
        CrmCase? found;
        lock (_gate) found = _cases.Find(c => c.Id == id);
        return found is null ? NotFound("incident", id) : Json(Shape(ToJson(found), http.Request.Query, null));
    }

    private IResult UpsertCase(Guid id, JsonObject body, HttpContext http)
    {
        CrmCase found;
        bool created;
        lock (_gate)
        {
            var existing = _cases.Find(c => c.Id == id);
            created = existing is null;
            found = existing ?? new CrmCase { Id = id, CreatedOn = systems.Now };

            var bind = Text(body, "customerid_contact@odata.bind");
            if (bind is not null)
            {
                var match = GuidPattern().Match(bind);
                if (!match.Success || !Guid.TryParse(match.Value, out var customer) || !_contacts.Exists(c => c.Id == customer))
                    return Bad($"'{bind}' does not point at a contact that exists.");
                found.CustomerId = customer;
            }
            if (created && found.CustomerId == Guid.Empty)
                return Bad("You should specify a parent contact or account. Set 'customerid_contact@odata.bind' to '/contacts(<id>)'.");

            found.Title = Text(body, "title") ?? found.Title;
            found.Description = Text(body, "description") ?? found.Description;
            if (created && found.Title.Length == 0) return Bad("An incident needs a 'title'.");
            if (created)
            {
                found.TicketNumber = $"CAS-{_nextCase++:D5}";
                _cases.Add(found);
            }
        }
        if (created) systems.Raise("crm", $"New case {found.TicketNumber}", found.Title);
        return Written(http, "incidents", id);
    }

    // ---- shaping ----

    private JsonObject ToJson(CrmContact c)
    {
        var owner = _users.Find(u => u.Id == c.OwnerId);
        return new JsonObject
        {
            ["contactid"] = c.Id,
            ["fullname"] = c.FullName,
            ["emailaddress1"] = c.Email,
            ["mobilephone"] = c.Mobile,
            ["governmentid"] = c.GovernmentId,
            ["kpb_segment"] = c.Segment,
            ["_ownerid_value"] = c.OwnerId,
            ["_ownerid_value@OData.Community.Display.V1.FormattedValue"] = owner?.FullName,
            ["createdon"] = c.CreatedOn,
        };
    }

    private static JsonObject ToJson(CrmUser u) => new()
    {
        ["systemuserid"] = u.Id,
        ["fullname"] = u.FullName,
        ["internalemailaddress"] = u.Email,
        ["address1_telephone1"] = u.Phone,
        ["title"] = u.Title,
    };

    private static JsonObject ToJson(CrmCase c) => new()
    {
        ["incidentid"] = c.Id,
        ["ticketnumber"] = c.TicketNumber,
        ["title"] = c.Title,
        ["description"] = c.Description,
        ["_customerid_value"] = c.CustomerId,
        ["statecode"] = c.Resolved ? 1 : 0,
        ["kpb_reply"] = c.Reply,
        ["createdon"] = c.CreatedOn,
    };

    private IResult List(IEnumerable<(JsonObject Row, Guid? Owner)> rows, IQueryCollection query)
    {
        var filter = query["$filter"].ToString();
        if (filter.Length > 0)
        {
            foreach (var clause in filter.Split(" and ", StringSplitOptions.TrimEntries))
            {
                var parts = FilterPattern().Match(clause);
                if (!parts.Success) return Bad($"This CRM only understands '<column> eq <value>' joined with 'and'. It could not read: {clause}");
                var (column, expected) = (parts.Groups[1].Value, parts.Groups[2].Value.Trim('\''));
                rows = rows.Where(r => string.Equals(r.Row[column]?.ToString().Trim('"'), expected, StringComparison.OrdinalIgnoreCase));
            }
        }
        if (int.TryParse(query["$top"], out var top)) rows = rows.Take(top);
        return Json(new JsonObject { ["value"] = new JsonArray([.. rows.Select(r => (JsonNode)Shape(r.Row, query, r.Owner))]) });
    }

    private JsonObject Shape(JsonObject row, IQueryCollection query, Guid? expandOwner)
    {
        var select = query["$select"].ToString();
        if (select.Length > 0)
        {
            var keep = select.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            foreach (var key in row.Select(p => p.Key).ToList())
                if (!keep.Contains(key) && !(key.Contains('@') && keep.Contains(key[..key.IndexOf('@')]))) row.Remove(key);
        }
        if (expandOwner is { } ownerId && query["$expand"].ToString().StartsWith("owninguser", StringComparison.Ordinal) && _users.Find(u => u.Id == ownerId) is { } owner)
            row["owninguser"] = ToJson(owner);
        return row;
    }

    private static string? Text(JsonObject body, string name) =>
        body.TryGetPropertyValue(name, out var node) && node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    private static IResult Json(JsonObject body) => Results.Json(body);

    private static IResult Written(HttpContext http, string set, Guid id)
    {
        http.Response.Headers["OData-Version"] = "4.0";
        http.Response.Headers["OData-EntityId"] = $"https://crm.internal{Root}/{set}({id})";
        return Results.NoContent();
    }

    private static IResult NotFound(string table, Guid id) =>
        Results.Json(new { error = new { code = "0x80040217", message = $"{table} With Id = {id} Does Not Exist" } }, statusCode: 404);

    private static IResult Bad(string message) =>
        Results.Json(new { error = new { code = "0x80040203", message } }, statusCode: 400);

    internal CrmSnapshot Export() { lock (_gate) return new CrmSnapshot([.. _contacts], [.. _cases]); }

    internal void Import(CrmSnapshot snapshot)
    {
        lock (_gate)
        {
            _contacts = snapshot.Contacts;
            _cases = snapshot.Cases;
            _nextCase = 1041 + _cases.Count;
        }
    }

    [GeneratedRegex("[0-9a-fA-F]{8}-[0-9a-fA-F-]{27}")] private static partial Regex GuidPattern();
    [GeneratedRegex(@"^\(?\s*([\w]+)\s+eq\s+('[^']*'|[\w-]+)\s*\)?$")] private static partial Regex FilterPattern();
}
