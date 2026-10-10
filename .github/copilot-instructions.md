# .NET Development Guidelines

## Clean Architecture for .NET

### Core Principles
- **Dependency Inversion**: Dependencies point inward toward the Domain layer
- **Independence**: Business logic is independent of frameworks, UI, and external concerns
- **Testability**: Business logic can be tested without UI, database, or external services
- **Layer Separation**: Clear boundaries between Domain, Application, Infrastructure, and Presentation layers

### Dependency Rules Matrix
```
✅ Infrastructure → Core
✅ Presentation → Core  
✅ Tests → Core
✅  Core + Infrastructure
❌ Core → Infrastructure
❌ Core → Presentation
```

**Mandatory Cleanup**: Delete `Class1.cs` from new class libraries and `UnitTest1.cs` from test projects.

### Domain Layer

The domain layer is the center of a Clean Architecture application. It contains the business logic and domain entities that are independent of any external concerns.

Use DDD principles when creating domain-layer aggregates, entities, and value objects, and use the FluentResults NuGet package to implement TryCreate methods for them.

#### Entities (use classes)
```csharp
public class SomeEntity
{
    private SomeEntity(string value) => Value = value;
    
    public string Value { get; private set; }
    
    public static Result<SomeEntity> TryCreate(string someValue)
    {
        if (string.IsNullOrWhiteSpace(someValue))
            return Result.Fail<SomeEntity>("Some value cannot be null or empty.");

        return Result.Ok(new SomeEntity(someValue));
    }
}
```

#### Value Objects (use records)
```csharp
public record EmailAddress
{
    private EmailAddress(string value) => Value = value;
    
    public string Value { get; init; }
    
    public static Result<EmailAddress> TryCreate(string email)
    {
        if (string.IsNullOrWhiteSpace(email) || !IsValidEmail(email))
            return Result.Fail<EmailAddress>("Invalid email format.");
            
        return Result.Ok(new EmailAddress(email));
    }
    
    private static bool IsValidEmail(string email)
    {
        return email.Contains("@") && email.Contains(".");
    }
}
```

**Requirements**:
- Prefer records for value objects and classes for entities
- Follow the concept of aggregate roots for related domain objects
- Aggregate roots and their children should be placed in their own folders
- **MUST** use FluentResults for TryCreate methods with Result<T> return type

#### Application Layer

The application layer is responsible for orchestrating the flow of data between the presentation layer and the domain layer. It contains use case interactors that implement the application business logic. The application layer should be encapsulated in a "Core" project.

#### Use Case Interactor Interface
```csharp
/// <summary>
/// Use case interactor interface.
/// </summary>
/// <typeparam name="TRequest">Request type.</typeparam>
/// <typeparam name="TOutput">Output type.</typeparam>
public interface IUseCaseInteractor<TRequest, TOutput>
{
    /// <summary>
    /// Handles the request.
    /// </summary>
    /// <param name="request">Request.</param>
    /// <returns>Output.</returns>
    Task<TOutput> HandleAsync(TRequest request);
}
```

#### Use Case Folder Structure
Each use case should be defined in its own folder under the UseCases folder, and each use case should have its own request and response records and a boundary interface. For example, if the use case is called "CreateUser", the folder structure would look like this:

```
UseCases/
└── CreateUser/
    ├── CreateUserRequest.cs
    ├── CreateUserResponse.cs
    ├── ICreateUserBoundary.cs
    └── CreateUserInteractor.cs
```

#### Boundary Interface Pattern
Use case boundary interfaces should have a TOutput type parameter and contain methods for relevant use case events. For example, if the use case is called "CreateUser", the boundary interface would look like this:

```csharp 
public interface ICreateUserBoundary<TOutput>
{
    TOutput UserCreated(CreateUserResponse response, TOutput output);
    TOutput UserAlreadyExists(CreateUserResponse response, TOutput output);
    TOutput ValidationFailed(CreateUserResponse response, TOutput output);
}
```

#### Complete Use Case Example
```csharp
public class CreateUserInteractor : IUseCaseInteractor<CreateUserRequest, Task>
{
    private readonly IUserRepository _userRepository;
    private readonly ICreateUserBoundary<Task> _boundary;

    public CreateUserInteractor(IUserRepository userRepository, ICreateUserBoundary<Task> boundary)
    {
        _userRepository = userRepository;
        _boundary = boundary;
    }

    public async Task<Task> HandleAsync(CreateUserRequest request)
    {
        var emailResult = EmailAddress.TryCreate(request.Email);
        if (emailResult.IsFailed)
            return _boundary.ValidationFailed(new CreateUserResponse(emailResult.Errors.First().Message), Task.CompletedTask);

        var existingUser = await _userRepository.GetByEmailAsync(emailResult.Value);
        if (existingUser != null)
            return _boundary.UserAlreadyExists(new CreateUserResponse("User already exists"), Task.CompletedTask);

        var userResult = User.TryCreate(request.Name, emailResult.Value);
        if (userResult.IsFailed)
            return _boundary.ValidationFailed(new CreateUserResponse(userResult.Errors.First().Message), Task.CompletedTask);

        await _userRepository.SaveAsync(userResult.Value);
        return _boundary.UserCreated(new CreateUserResponse("User created successfully"), Task.CompletedTask);
    }
}
```

#### External Interfaces

External interfaces are defined in the `ExternalInterfaces` folder of the Core project. These interfaces should be implemented by the Infrastructure layer to provide access to external systems, such as databases, message queues, and web services.

Example repository interface:
```csharp
public interface IUserRepository
{
    Task<User?> GetByEmailAsync(EmailAddress email);
    Task<User?> GetByIdAsync(UserId id);
    Task SaveAsync(User user);
    Task DeleteAsync(UserId id);
}
```

### Infrastructure Layer

The infrastructure layer is responsible for providing technical capabilities to the application, such as data access, messaging, and external service integration. It contains implementations of the external interfaces defined in the Core project. It can be comprised of many projects depending on the specific technical requirements.

For example, if there's an external interface in the Core project, `IChatCompletionService.cs`, there could be a project named `{AppName}.Infrastructure.SKChatCompletionService.csproj`, which communicates that Semantic Kernel is used to implement the interface.

#### Repository Implementation Example
```csharp
public class UserRepository : IUserRepository
{
    private readonly DbContext _context;

    public UserRepository(DbContext context)
    {
        _context = context;
    }

    public async Task<User?> GetByEmailAsync(EmailAddress email)
    {
        return await _context.Users
            .FirstOrDefaultAsync(u => u.Email.Value == email.Value);
    }

    public async Task SaveAsync(User user)
    {
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
    }
}
```

### Presentation Layer

The presentation layer is responsible for handling user interactions and displaying information to the user or downstream systems. It contains the user interface components and is typically implemented as a separate project, such as a Web API or console app.

Presenters should be placed in folders corresponding to Use Case for easy discovery.

For Web APIs, use ASP.NET Core minimal APIs.

#### Presenter Example
```csharp
public class CreateUserPresenter : ICreateUserBoundary<IResult>
{
    public IResult UserCreated(CreateUserResponse response, IResult output)
    {
        return Results.Created("/users/{id}", new { Message = response.Message });
    }

    public IResult UserAlreadyExists(CreateUserResponse response, IResult output)
    {
        return Results.Conflict(new { Error = response.Message });
    }

    public IResult ValidationFailed(CreateUserResponse response, IResult output)
    {
        return Results.BadRequest(new { Error = response.Message });
    }
}
```

### Testing

Use NUnit for tests and Moq for mocking external interfaces in use case unit tests. Ensure there's only one assertion per test.

#### Required Packages
- **NUnit**: Testing framework
- **Moq**: Mocking external interfaces
- **FluentAssertions**: Readable assertions

#### TDD Workflow
1. Write failing unit test first
2. Implement minimum code to pass
3. Refactor while keeping tests green
4. Ensure one assertion per test method

#### Test Structure Example
```csharp
[Fact]
public void TryCreate_WithValidValue_ShouldReturnSuccess()
{
    // Arrange
    var validValue = "test@example.com";
    
    // Act
    var result = EmailAddress.TryCreate(validValue);
    
    // Assert
    result.IsSuccess.Should().BeTrue();
}

[Fact]
public void HandleAsync_WithValidRequest_ShouldCallUserCreated()
{
    // Arrange
    var request = new CreateUserRequest("John", "john@example.com");
    var mockRepository = new Mock<IUserRepository>();
    var mockBoundary = new Mock<ICreateUserBoundary<Task>>();
    var interactor = new CreateUserInteractor(mockRepository.Object, mockBoundary.Object);
    
    // Act
    await interactor.HandleAsync(request);
    
    // Assert
    mockBoundary.Verify(b => b.UserCreated(It.IsAny<CreateUserResponse>(), It.IsAny<Task>()), Times.Once);
}
```

After creating tests, ensure they pass before moving on. Make sure all files are saved before running the tests.

### Validation Checklist

Use this checklist to verify compliance with Clean Architecture principles:

- [ ] **Dependencies**: All dependencies point inward toward Core
- [ ] **FluentResults**: Used for all domain validation with Result<T> return type
- [ ] **Use Case Structure**: Each use case has exactly 4 files (Request, Response, Boundary, Interactor)
- [ ] **Project References**: No Core project references to Infrastructure or Presentation
- [ ] **Testing**: All tests pass before proceeding to next step
- [ ] **TDD**: Tests written before implementation
- [ ] **Domain Logic**: No external dependencies in Domain layer
- [ ] **Aggregate Structure**: Related entities grouped under aggregate root folders
- [ ] **Boundary Interfaces**: Presenter interfaces properly implemented

### Common Mistakes to Avoid

- ❌ Referencing Infrastructure from Core
- ❌ Putting business logic in presentation layer
- ❌ Skipping FluentResults for domain validation
- ❌ Multiple assertions in single test
- ❌ Direct database calls from use cases
- ❌ Missing boundary interfaces for use cases
- ❌ Forgetting to delete default Class1.cs and UnitTest1.cs files

## Context and scope
- Existing .NET 8 solution containing ASP.NET Core APIs, console applications, and libraries.
- Follow Clean Architecture and the existing layered structure.
- Read the relevant code and existing conventions before making changes.
- Apply these rules to new or modified code; avoid reformatting unrelated files.
- Do not change the .NET version, architecture, or dependencies unless required by the task.
- Follow .editorconfig. Report conflicts with these instructions.

## Communication
- Explain changes in French.
- Write code identifiers, comments, commit messages, pull requests, and documentation in English.
- Comment on non-obvious decisions rather than restating the code.
- Finish with a summary of changes and verification results; identify checks that could not be run.

## Naming
- Use PascalCase for classes, records, structs, enums, methods, properties, and constants: CustomerService, MaximumRetryCount.
- Prefix interfaces with I: ICustomerService.
- Use camelCase for parameters and local variables: customerId.
- Use _camelCase for private fields: _customerService.
- Add the Async suffix to asynchronous methods returning Task or ValueTask, except when an existing contract requires a different signature.
- Use descriptive English names and avoid ambiguous abbreviations.

## Formatting and C# style
- Declare one type per file: class, interface, record, struct, or enum. Match the file name to the type name.
- Use 4 spaces for indentation, without tabs.
- Consistently indent nested blocks and continuation lines in multiline expressions, calls, and method chains.
- Place opening braces on a new line and use braces even for single-statement blocks.
- Write one statement per line; do not combine multiple statements on the same line. This rule does not split the clauses of a for loop header.
- Add spaces around operators and after the if, for, foreach, and while keywords.
- Prefer file-scoped namespaces.
- Place using directives at the top of the file, outside the namespace, with System directives first.
- Use var when the type is apparent; otherwise, specify the type explicitly.
- Prefer C# type keywords: int, string, bool.
- Use readonly for fields that do not change after construction.
- Use expression-bodied methods (=>) for short methods when they remain readable.
- Prioritize readability over brevity: use descriptive names, intermediate steps, and line breaks when they improve understanding.
- Break down complex expressions and avoid nested ternary expressions or hard-to-read method chains.
- Prefer simple, readable code over unnecessary abstractions. Use a regular method body instead of => when it improves readability.

## Nullable references and asynchronous code
- Use nullable annotations and explicitly handle missing values.
- If nullable reference types are not enabled, propose enabling them as a separate change; do not modify the entire solution for a local task.
- Avoid the null-forgiving operator (!) unless justified.
- Use async/await for asynchronous I/O operations.
- Avoid .Result and .Wait() in asynchronous flows.
- Pass CancellationToken to operations that support it.
- Avoid async void except for event handlers that require it.

## Architecture and persistence
- Respect existing layer boundaries and dependencies.
- Keep the domain independent of EF Core, ADO.NET, and API or console interfaces.
- Keep controllers focused on HTTP: request validation, service calls, and responses.
- Place business logic in the layers defined by the existing architecture.
- Follow existing dependency injection conventions.
- Place EF Core and ADO.NET implementations in Infrastructure according to the solution structure.
- Preserve each feature's existing data access mechanism unless a change is explicitly needed.
- Parameterize ADO.NET SQL queries; never concatenate user input into SQL.
- Follow existing conventions for transactions and connection and DbContext lifetimes.
- Add a dependency only for a concrete need and explain the choice.

## Errors and logging
- Do not hide exceptions with empty catch blocks.
- Use the existing logging mechanism and structured messages with named parameters.
- Never log secrets or sensitive data.

## Tests and verification
- Use NUnit and the existing testing tools.
- Name tests MethodName_Scenario_ExpectedResult.
- Organize tests into Arrange / Act / Assert sections separated by blank lines.
- Add or update tests when behavior changes; cover relevant success cases, errors, and edge cases.
- From the appropriate directory, run dotnet build for the solution and dotnet test for the affected test projects.
- Use explicit solution or project paths when multiple solutions or projects exist.
- Never report a check as successful unless it was actually run.
